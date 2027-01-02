using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using Dalamud.Bindings.ImGui;
using Dalamud.Interface;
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
        var busy = BulkRunBusyReason();
        using (ButtonStyle())
        using (ImRaii.Disabled(bidCount == 0 || busy != null))
        {
            if (Widgets.Button(FontAwesomeIcon.Gavel, "Collect results##bidcollect")) lotteryRun.StartCollect();
        }
        if (ImGui.IsItemHovered(ImGuiHoveredFlags.AllowWhenDisabled))
            Ui.Tooltip(busy ?? (bidCount == 0 ? "No bids to collect." : "Visit every bid's placard: take refunds, pause on a win."));

        ImGui.SameLine();
        using (ButtonStyle())
        {
            if (Widgets.Button(FontAwesomeIcon.Link, "Chain bids##bidchain"))
            {
                chainEditing   = true;
                chainParsedFor = null; // Text left from last time, bids may have changed since
            }
        }
        if (ImGui.IsItemHovered()) Ui.Tooltip("Paste /hw bid lines and run them in order.");
    }

    // In place of the table: paste box, a checked preview of every line, then Start
    private void DrawChainEditor()
    {
        var btnSize = new Vector2(UiConst.DialogButtonWidth, 0);
        ImGui.Indent(8f);

        Ui.Title("Chain bids");
        ImGui.PushTextWrapPos(ImGui.GetContentRegionAvail().X + ImGui.GetCursorPosX() - 8f);
        DimWrapped("One /hw line per bid, run top to bottom, e.g. /hw Ragnarok 2 mist 5 30 bid:fc. " +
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

        var ready      = chainLines.Count(l => l.Ready);
        var alreadyBid = chainLines.Count(l => l.Existing != null);
        var problems   = chainLines.Count - ready - alreadyBid;
        if (chainLines.Count > 0)
        {
            ImGui.Dummy(new Vector2(0, 2));
            DrawChainPreview();
            Ui.DimmedText($"{ready} bid(s) ready" + (alreadyBid > 0 ? $", {alreadyBid} already bid (skipped)" : ""));
            if (problems > 0)
            {
                ImGui.SameLine();
                Ui.RedText($"{problems} line(s) to fix first");
            }
        }

        ImGui.Dummy(new Vector2(0, 4));
        var busy   = BulkRunBusyReason();
        var reason = busy ?? (chainLines.Count == 0 ? "Paste some lines first." : problems > 0 ? "Fix the red lines first." :
            ready == 0 ? "Every line already has a bid." : null);
        using (Styles.GreenButton())
        using (ImRaii.Disabled(reason != null))
        {
            if (ImGui.Button("Start##chainstart", btnSize))
            {
                lotteryRun.StartChain([.. chainLines.Where(l => l.Ready).Select(l => l.Bid!)]);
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
        const ImGuiTableFlags flags = ConfigTable.Lines |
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
            ConfigTable.PaintRow();
            ImGui.TableNextColumn();
            Ui.DimmedText(line.Number.ToString());

            if (line.Bid is not { } bid)
            {
                ImGui.TableNextColumn();
                Ui.RedText(line.Error ?? "Can't read this line");
                if (ImGui.IsItemHovered()) Ui.Tooltip(line.Text);
                continue;
            }

            if (line.Existing is { } existing)
            {
                ImGui.TableNextColumn();
                Ui.DimmedText(bid.Char.Name);
                ImGui.TableNextColumn();
                Ui.DimmedText(bid.Char.WorldSlot);
                ImGui.TableNextColumn();
                Ui.DimmedText($"{bid.District} W{bid.Ward} P{bid.Plot}");
                ImGui.TableNextColumn();
                Ui.DimmedText($"{(bid.Type == BidType.FC ? "FC" : "Private")}, already bid");
                if (ImGui.IsItemHovered()) Ui.Tooltip($"Tracked bid: {existing.District} W{existing.Ward} P{existing.Plot}");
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

        if (DrawBulkRun(lotteryRun))
        {
            EndSection();
            return;
        }

        if (chainEditing)
        {
            DrawChainEditor();
            EndSection();
            return;
        }

        DrawTableToolbar(ref bidFilter, "##bidfilter", LoadBids, "Refresh##bidrefresh",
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
