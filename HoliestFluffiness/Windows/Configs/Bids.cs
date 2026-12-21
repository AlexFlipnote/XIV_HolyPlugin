using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using Dalamud.Bindings.ImGui;
using Dalamud.Interface.Utility.Raii;
using HoliestFluffiness.Handlers;

namespace HoliestFluffiness.Windows;

public partial class ConfigWindow
{
    private List<(HousingBidRecord Bid, CharacterRecord? Char)>? cachedBids;
    private string bidFilter = "";
    private readonly LotteryRunHandler lotteryRun;
    private readonly Func<string?> switchBusyReason;
    private int seenCollectVersion;

    // Chain bids editor: the pasted text lives only here, never in the config (plots change every period)
    private bool chainEditing;
    private string chainText = "";
    private string? chainParsedFor;
    private List<ChainLine> chainLines = [];

    private void LoadBids()
    {
        var allBids  = characterDb.GetAllBids();
        var allChars = characterDb.GetAll();
        cachedBids   = [.. allBids.Select(b => (b, allChars.FirstOrDefault(c => c.Key == b.CharacterKey))).OrderBy(x => x.Item1.BidDate)];
    }

    private List<TableColumn<(HousingBidRecord Bid, CharacterRecord? Char)>> BuildBidColumns(bool lifestreamOn, string? currentKey, Action<int> onDelete)
    {
        return
        [
            new("Bid placed", 0, ImGuiTableColumnFlags.DefaultSort | ImGuiTableColumnFlags.PreferSortAscending, 0,
                t => t.Bid.BidDate,
                t => ImGui.TextUnformatted(t.Bid.BidDate.ToLocalTime().ToString("yyyy-MM-dd"))),
            new("Character", 1, ImGuiTableColumnFlags.NoHide, 0,
                t => t.Char?.Name ?? t.Bid.CharacterKey,
                t =>
                {
                    var (bid, rec) = t;
                    if (rec != null)
                    {
                        bool isCurrent = currentKey != null && rec.Key == currentKey;
                        if (isCurrent)
                        {
                            Ui.GreenText(rec.Name);
                        }
                        else if (lifestreamOn)
                        {
                            using (ImRaii.PushColor(ImGuiCol.Text, Theme.ColGold))
                            {
                                if (ImGui.Selectable($"{rec.Name}##sel{bid.Id}", false, ImGuiSelectableFlags.None))
                                    onGoToBid(rec, bid);
                            }
                            Ui.TooltipOnHover($"Switch to {rec.Name} and teleport to {bid.District} W{bid.Ward} P{bid.Plot}");
                        }
                        else
                        {
                            ImGui.TextUnformatted(rec.Name);
                        }
                    }
                    else
                    {
                        Ui.DimmedText(bid.CharacterKey);
                    }
                }),
            new("World", 2, ImGuiTableColumnFlags.None, 0,
                t => t.Char?.World ?? "",
                t =>
                {
                    if (t.Char == null) return;
                    ImGui.TextUnformatted(t.Char.WorldSlot);
                }),
            new("Location", 3, ImGuiTableColumnFlags.None, 0,
                t => t.Bid.District,
                t => ImGui.TextUnformatted($"{t.Bid.District} W{t.Bid.Ward} P{t.Bid.Plot}")),
            new("Bid#", 4, ImGuiTableColumnFlags.None, 0,
                t => t.Bid.BidNumber,
                t => ImGui.TextUnformatted(t.Bid.BidNumber.ToString())),
            new("Type", 5, ImGuiTableColumnFlags.None, 0,
                t => t.Bid.BidType,
                t => ImGui.TextUnformatted(t.Bid.BidType == BidType.Private ? "Private" : "FC")),
            new("Actions", 6,
                ImGuiTableColumnFlags.NoSort | ImGuiTableColumnFlags.WidthFixed | ImGuiTableColumnFlags.NoHide | ImGuiTableColumnFlags.NoResize | ImGuiTableColumnFlags.NoHeaderLabel, 0,
                null,
                t =>
                {
                    using (ButtonStyle())
                    {
                        if (Widgets.CtrlDeleteButton($"{t.Bid.Id}", "this bid")) onDelete(t.Bid.Id);
                    }
                }),
        ];
    }

    private void DrawCollectButton(int bidCount)
    {
        var busy = switchBusyReason();
        using (ButtonStyle())
        using (ImRaii.Disabled(bidCount == 0 || busy != null))
        {
            if (ImGui.Button("Collect results##bidcollect")) lotteryRun.StartCollect();
        }
        if (ImGui.IsItemHovered(ImGuiHoveredFlags.AllowWhenDisabled))
            Ui.Tooltip(busy ?? (bidCount == 0 ? "No bids to collect." : "Visit every bid's placard: take refunds, pause on a win."));

        ImGui.SameLine();
        using (ButtonStyle())
        {
            if (ImGui.Button("Chain bids##bidchain")) chainEditing = true;
        }
        if (ImGui.IsItemHovered()) Ui.Tooltip("Paste /hw bid lines and run them in order.");
    }

    // In place of the table: paste box, a checked preview of every line, then Start
    private void DrawChainEditor()
    {
        var btnSize = new Vector2(UiConst.DialogButtonWidth, 0);
        ImGui.Indent(8f);

        Ui.GoldText("Chain bids");
        ImGui.PushTextWrapPos(ImGui.GetContentRegionAvail().X + ImGui.GetCursorPosX() - 8f);
        Ui.DimmedTextWrapped("One /hw line per bid, run top to bottom, e.g. /hw Ragnarok 2 mist 5 30 bid:fc. " +
            "Lines starting with # are skipped. Nothing here is saved.");
        ImGui.PopTextWrapPos();
        ImGui.Dummy(new Vector2(0, 2));

        using (InputStyle())
            ImGui.InputTextMultiline("##chaintext", ref chainText, 65536, new Vector2(-8f, 140f));

        if (chainParsedFor != chainText)
        {
            chainLines     = lotteryRun.ParseChain(chainText);
            chainParsedFor = chainText;
        }

        var ready    = chainLines.Count(l => l.Bid != null);
        var problems = chainLines.Count - ready;
        if (chainLines.Count > 0)
        {
            ImGui.Dummy(new Vector2(0, 2));
            DrawChainPreview();
            Ui.DimmedText($"{ready} bid(s) ready");
            if (problems > 0)
            {
                ImGui.SameLine();
                Ui.RedText($"{problems} line(s) to fix first");
            }
        }

        ImGui.Dummy(new Vector2(0, 4));
        var busy   = switchBusyReason();
        var reason = busy ?? (chainLines.Count == 0 ? "Paste some lines first." : problems > 0 ? "Fix the red lines first." : null);
        using (Styles.GreenButton())
        using (ImRaii.Disabled(reason != null))
        {
            if (ImGui.Button("Start##chainstart", btnSize))
            {
                lotteryRun.StartChain([.. chainLines.Select(l => l.Bid!)]);
                if (lotteryRun.IsRunning)
                {
                    chainEditing   = false;
                    chainText      = "";
                    chainParsedFor = null;
                    chainLines     = [];
                }
            }
        }
        if (reason != null && ImGui.IsItemHovered(ImGuiHoveredFlags.AllowWhenDisabled)) Ui.Tooltip(reason);
        ImGui.SameLine();
        using (StopButtonStyle())
        {
            if (ImGui.Button("Cancel##chaincancel", btnSize)) chainEditing = false;
        }

        ImGui.Unindent(8f);
    }

    private void DrawChainPreview()
    {
        var rowH   = ImGui.GetTextLineHeightWithSpacing() + 2f;
        var height = Math.Min(220f, rowH * (chainLines.Count + 1) + 4f);
        const ImGuiTableFlags flags = ImGuiTableFlags.RowBg | ImGuiTableFlags.BordersInnerH |
                                      ImGuiTableFlags.SizingFixedFit | ImGuiTableFlags.ScrollY;
        if (!ImGui.BeginTable("##chainpreview", 5, flags, new Vector2(-8f, height))) return;

        ImGui.TableSetupScrollFreeze(0, 1);
        ImGui.TableSetupColumn("Line");
        ImGui.TableSetupColumn("Character");
        ImGui.TableSetupColumn("World");
        ImGui.TableSetupColumn("Plot");
        ImGui.TableSetupColumn("Type", ImGuiTableColumnFlags.WidthStretch);
        using (Styles.TableHeader()) ImGui.TableHeadersRow();

        foreach (var line in chainLines)
        {
            ImGui.TableNextRow();
            ImGui.TableNextColumn();
            Ui.DimmedText(line.Number.ToString());

            if (line.Bid is not { } bid)
            {
                ImGui.TableNextColumn();
                Ui.RedText(line.Error ?? "Can't read this line");
                if (ImGui.IsItemHovered()) Ui.Tooltip(line.Text);
                continue;
            }

            ImGui.TableNextColumn();
            ImGui.TextUnformatted(bid.Char.Name);
            ImGui.TableNextColumn();
            ImGui.TextUnformatted(bid.Char.WorldSlot);
            ImGui.TableNextColumn();
            ImGui.TextUnformatted($"{bid.District} W{bid.Ward} P{bid.Plot}");
            ImGui.TableNextColumn();
            ImGui.TextUnformatted(bid.Type == BidType.FC ? "FC" : "Private");
        }
        ImGui.EndTable();
    }

    // In place of the table while a collect or chain run is going, and its summary once it ends; centred in the section
    private void DrawCollectProgress()
    {
        const float barWidth = 320f;
        var btnW    = UiConst.DialogButtonWidth;
        var btnSize = new Vector2(btnW, 0);
        var spacing = ImGui.GetStyle().ItemSpacing.X;
        ImGui.Dummy(new Vector2(0, 12));

        if (lotteryRun.Result is { } result && !lotteryRun.IsRunning)
        {
            var chain = result.Kind == LotteryRunKind.Chain;
            CenteredText(chain ? (result.Finished ? "Chain bids done" : "Chain bids stopped")
                               : (result.Finished ? "All bids checked" : "Collecting stopped"), Theme.ColGold);
            CenteredText(chain ? $"Placed {result.Succeeded} of {result.Total} bid(s)."
                               : $"Checked {result.Checked} of {result.Total}, {result.Succeeded} refund(s) taken.", null);
            if (result.Won.Count > 0)
            {
                ImGui.Dummy(new Vector2(0, 2));
                CenteredText("Won:", Theme.ColGold);
                foreach (var w in result.Won) CenteredText(w, null);
            }
            if (result.Skipped.Count > 0)
            {
                ImGui.Dummy(new Vector2(0, 2));
                CenteredText("Skipped:", null);
                foreach (var sk in result.Skipped) CenteredText(sk, Theme.ColWhiteDim);
            }
            if (result.Leftover.Count > 0)
            {
                ImGui.Dummy(new Vector2(0, 2));
                CenteredText($"{result.Leftover.Count} line(s) got no bid in.", Theme.ColWhiteDim);
            }

            ImGui.Dummy(new Vector2(0, 6));
            var copyW = result.Leftover.Count > 0 ? ImGui.CalcTextSize("Copy remaining lines").X + ImGui.GetStyle().FramePadding.X * 2 : 0;
            Ui.CenterCursorForWidth(btnW + (copyW > 0 ? copyW + spacing : 0));
            if (copyW > 0)
            {
                using (Styles.GoldButton())
                {
                    if (ImGui.Button("Copy remaining lines##chaincopy"))
                        ImGui.SetClipboardText(string.Join("\n", result.Leftover));
                }
                if (ImGui.IsItemHovered()) Ui.Tooltip("Skipped and unreached lines, ready to paste into Chain bids again.");
                ImGui.SameLine();
            }
            using (StopButtonStyle())
            {
                if (ImGui.Button("OK##bidcollectok", btnSize)) lotteryRun.ClearResult();
            }
            return;
        }

        var c = lotteryRun;
        CenteredText(
            !c.IsPaused       ? (c.Kind == LotteryRunKind.Chain ? "Placing chain bids" : "Collecting lottery results") :
            c.PausedOnError   ? "Paused: this bid needs a look" :
            c.PauseReason != null ? "Lottery won!" : "Paused",
            Theme.ColGold);

        if (c.CurrentCharacter is { } name)
            CenteredText($"{(c.IsPaused && !c.PausedOnError ? "Next: " : "")}{name}, {c.CurrentPlot}", null);

        var status = c.IsPaused ? c.PauseReason : c.PauseRequested ? "Pausing after this bid..." : c.Status;
        if (!string.IsNullOrEmpty(status))
        {
            if (ImGui.CalcTextSize(status).X <= barWidth)
            {
                CenteredText(status, Theme.ColWhiteDim);
            }
            else
            {
                Ui.CenterCursorForWidth(barWidth);
                ImGui.PushTextWrapPos(ImGui.GetCursorPosX() + barWidth);
                Ui.DimmedTextWrapped(status);
                ImGui.PopTextWrapPos();
            }
        }

        ImGui.Dummy(new Vector2(0, 4));
        Ui.CenterCursorForWidth(barWidth);
        DrawGoldBar(c.Total == 0 ? 0 : (float)c.Done / c.Total, barWidth, $"{c.Done}/{c.Total}");
        var stats = c.Kind == LotteryRunKind.Chain
            ? $"Placed: {c.Placed}"
            : $"Refunds: {c.Refunded}" + (c.Won.Count > 0 ? $", won: {c.Won.Count}" : "");
        if (c.Remaining is { } left && c.Done < c.Total) stats += $", about {FormatDuration(left)} left";
        CenteredText(stats, Theme.ColWhiteDim);
        ImGui.Dummy(new Vector2(0, 6));

        var buttons = c.IsPaused && c.PausedOnError ? 3 : 2;
        Ui.CenterCursorForWidth(btnW * buttons + spacing * (buttons - 1));
        if (!c.IsPaused)
        {
            using (Styles.GoldButton())
            using (ImRaii.Disabled(c.PauseRequested))
            {
                if (ImGui.Button("Pause##bidcollect", btnSize)) c.RequestPause();
            }
            if (ImGui.IsItemHovered(ImGuiHoveredFlags.AllowWhenDisabled)) Ui.Tooltip("Pauses once the current bid is done.");
        }
        else
        {
            using (Styles.GreenButton())
            {
                if (ImGui.Button(c.PausedOnError ? "Retry##bidcollect" : "Resume##bidcollect", btnSize)) c.Resume();
            }
            if (c.PausedOnError)
            {
                ImGui.SameLine();
                using (StopButtonStyle())
                {
                    if (ImGui.Button("Skip##bidcollect", btnSize)) c.Skip();
                }
                if (ImGui.IsItemHovered()) Ui.Tooltip("Leave this bid and go on with the next one.");
            }
        }
        ImGui.SameLine();
        using (StopButtonStyle())
        {
            if (ImGui.Button("Stop##bidcollect", btnSize)) c.Stop();
        }
    }

    // Same look as the media player's bar: gold fill, the label outlined so it reads over both halves
    private static void DrawGoldBar(float fraction, float width, string label)
    {
        var pos  = ImGui.GetCursorScreenPos();
        var size = new Vector2(width, ImGui.GetFrameHeight());
        using (ImRaii.PushColor(ImGuiCol.PlotHistogram, Theme.ColGold, Theme.UseCustom)
                     .Push(ImGuiCol.FrameBg, Theme.ColGoldSub, Theme.UseCustom))
            ImGui.ProgressBar(fraction, size, "");

        var labelSize = ImGui.CalcTextSize(label);
        OverlayDraw.DrawTextShadowed(ImGui.GetWindowDrawList(), label, pos + (size - labelSize) / 2f, 2);
    }

    private static void CenteredText(string text, Vector4? color)
    {
        Ui.CenterCursorForWidth(ImGui.CalcTextSize(text).X);
        if (color is { } col) Ui.ColoredText(col, text);
        else ImGui.TextUnformatted(text);
    }

    // The theme's grey steps one notch lighter than Styles.GreyButton: plain grey vanishes on this window's background
    private static UiScope StopButtonStyle() => new(
        ImRaii.PushColor(ImGuiCol.Button, Theme.ColGreyHov)
            .Push(ImGuiCol.ButtonHovered, Theme.ColGreyAct)
            .Push(ImGuiCol.ButtonActive, Theme.ColGreyAct)
            .Push(ImGuiCol.Text, Theme.ColWhite));

    private static string FormatDuration(TimeSpan t) =>
        t.TotalMinutes >= 60 ? $"{(int)t.TotalHours}h {t.Minutes}m" :
        t.TotalMinutes >= 1  ? $"{(int)Math.Ceiling(t.TotalMinutes)} min" :
                               "less than a minute";

    private void DrawBidsSection()
    {
        if (cachedBids == null || seenCollectVersion != lotteryRun.Version)
        {
            seenCollectVersion = lotteryRun.Version;
            LoadBids();
        }

        bool lifestreamOn  = LifestreamIpc.IsLoaded();
        string? currentKey = Player.CurrentKey(objectTable);

        int bidCount = cachedBids?.Count ?? 0;
        BeginSection(
            bidCount > 0 ? $"Bids ({bidCount})" : "Bids",
            "Housing lottery bids are tracked automatically when you place or confirm a bid. " +
            "Once the lottery concludes, whether you win and claim the plot, get refunded, or simply lose, the entry is removed automatically, anything still listed here is still an active, unresolved bid.",
            id: "Bids");

        if (lotteryRun.IsRunning || lotteryRun.Result != null)
        {
            DrawCollectProgress();
            EndSection();
            return;
        }

        if (chainEditing)
        {
            DrawChainEditor();
            EndSection();
            return;
        }

        DrawTableToolbar(ref bidFilter, "##bidfilter", LoadBids, "Refresh##bidrefresh", "##bidtable",
            () => DrawCollectButton(bidCount));

        int? pendingDelete = null;
        var columns = BuildBidColumns(lifestreamOn, currentKey, id => pendingDelete = id);

        var filter = bidFilter.Trim();
        var rows = cachedBids ?? [];
        ConfigTable.DrawDataTable(
            "##bidtable",
            columns,
            ref rows,
            t => t.Bid.Id,
            t => filter.Length == 0
                || (t.Char?.Name ?? "").Contains(filter, StringComparison.OrdinalIgnoreCase)
                || (t.Char?.World ?? "").Contains(filter, StringComparison.OrdinalIgnoreCase)
                || t.Bid.District.Contains(filter, StringComparison.OrdinalIgnoreCase),
            tableFlags: ConfigTable.FitScrollFlags);
        cachedBids = rows;

        if (pendingDelete != null) { characterDb.DeleteBid(pendingDelete.Value); LoadBids(); }

        EndSection();
    }
}
