using System;
using System.Numerics;
using Dalamud.Bindings.ImGui;
using Dalamud.Interface.Windowing;
using HoliestFluffiness.Handlers;

namespace HoliestFluffiness.Windows;

// Lists characters whose private estate is close to auto-demolition, each with a button that logs in
// and heads home. Rows drop off live as each house is entered; once none are left it says so.
public sealed class HouseReminderWindow : Window
{
    private const float ContentWidth = 420f;
    private const float ButtonWidth  = 90f;
    private const int   MaxRowsShown = 8;

    private readonly HouseReminderHandler handler;
    private readonly Action<CharacterRecord> goHome;
    private readonly Func<string?> currentCharacterKey;
    private readonly Func<string?> busyReason;

    public HouseReminderWindow(HouseReminderHandler handler, Action<CharacterRecord> goHome,
        Func<string?> currentCharacterKey, Func<string?> busyReason)
        : base("House Reminder##HFHouseReminder",
               ImGuiWindowFlags.AlwaysAutoResize | ImGuiWindowFlags.NoScrollbar | ImGuiWindowFlags.NoCollapse)
    {
        this.handler             = handler;
        this.goHome              = goHome;
        this.currentCharacterKey = currentCharacterKey;
        this.busyReason          = busyReason;
        ShowCloseButton    = false;
        RespectCloseHotkey = false;
    }

    public override void PreOpenCheck() => IsOpen = handler.IsOpen;

    public override void PreDraw()
    {
        // Centred the first time only; after that ImGui remembers where it was left
        ImGui.SetNextWindowPos(ImGui.GetMainViewport().GetCenter(), ImGuiCond.FirstUseEver, new Vector2(0.5f, 0.5f));
        Styles.PushPopupTheme();
        ImGui.PushStyleVar(ImGuiStyleVar.WindowPadding, new Vector2(16, 12));
        ImGui.PushStyleVar(ImGuiStyleVar.FrameRounding, 4f);
    }

    public override void PostDraw()
    {
        Styles.PopPopupTheme();
        ImGui.PopStyleVar(2);
    }

    public override void Draw()
    {
        var risks = handler.GetAtRisk();
        if (risks.Count == 0) DrawAllSafe();
        else DrawRisks(risks);
    }

    private void DrawAllSafe()
    {
        Ui.GreenText("Everyone is safe!");
        ImGui.Dummy(new Vector2(0, 4));
        Ui.DimmedText("Every private house has been visited recently.");
        Ui.DimmedText("Nothing is at risk of being demolished.");
        ImGui.Dummy(new Vector2(ContentWidth, 4));

        const float btnW = 80f;
        Ui.CenterCursorForWidth(btnW);
        Styles.PushGreenButton();
        if (ImGui.Button("OK", new Vector2(btnW, 0)))
            handler.Close();
        Styles.PopGreenButton();
    }

    private void DrawRisks(System.Collections.Generic.IReadOnlyList<HouseRisk> risks)
    {
        Ui.GoldText(risks.Count == 1 ? "1 house needs a visit" : $"{risks.Count} houses need a visit");
        ImGui.Dummy(new Vector2(0, 2));
        ImGui.PushTextWrapPos(ImGui.GetCursorPosX() + ContentWidth);
        Ui.DimmedTextWrapped($"A private house is demolished after {HouseReminderHandler.DemolitionDays} days " +
            "without its owner going inside. Entering the house resets the timer.");
        ImGui.PopTextWrapPos();
        ImGui.Dummy(new Vector2(0, 4));

        var busy       = busyReason();
        var currentKey = currentCharacterKey();
        var rowH       = ImGui.GetTextLineHeightWithSpacing() * 2 + ImGui.GetStyle().CellPadding.Y * 2;
        var scroll     = risks.Count > MaxRowsShown;
        if (scroll) ImGui.BeginChild("##hfhouserisks", new Vector2(ContentWidth, rowH * MaxRowsShown), false);

        if (ImGui.BeginTable("##hfhouserisktable", 3, ImGuiTableFlags.SizingFixedFit | ImGuiTableFlags.PadOuterX,
                new Vector2(scroll ? ContentWidth - ImGui.GetStyle().ScrollbarSize : ContentWidth, 0)))
        {
            ImGui.TableSetupColumn("##who",    ImGuiTableColumnFlags.WidthStretch);
            ImGui.TableSetupColumn("##status", ImGuiTableColumnFlags.WidthFixed);
            ImGui.TableSetupColumn("##go",     ImGuiTableColumnFlags.WidthFixed, ButtonWidth);

            foreach (var r in risks)
                DrawRow(r, currentKey, busy);

            ImGui.EndTable();
        }

        if (scroll) ImGui.EndChild();

        ImGui.Dummy(new Vector2(ContentWidth, 4));
        const float btnW = 80f;
        Ui.CenterCursorForWidth(btnW);
        Styles.PushGreyButton();
        if (ImGui.Button("Later", new Vector2(btnW, 0)))
            handler.Close();
        Styles.PopGreyButton();
        if (ImGui.IsItemHovered())
            Ui.Tooltip("Close the reminder. It comes back on the next game start, or from the Database settings.");
    }

    private void DrawRow(HouseRisk r, string? currentKey, string? busy)
    {
        var rec       = r.Character;
        var isCurrent = rec.Key == currentKey;

        ImGui.TableNextRow();
        ImGui.TableSetColumnIndex(0);
        ImGui.TextUnformatted(isCurrent ? $"{rec.Name} @ {rec.World} (you)" : $"{rec.Name} @ {rec.World}");
        Ui.DimmedText(r.House);

        ImGui.TableSetColumnIndex(1);
        DrawStatus(r);

        ImGui.TableSetColumnIndex(2);
        ImGui.PushID(rec.Key);
        ImGui.BeginDisabled(busy != null);
        Styles.PushBlueButton();
        var label = isCurrent ? "Go home" : "Log in";
        if (ImGui.Button(label, new Vector2(ButtonWidth, ImGui.GetTextLineHeightWithSpacing() * 2)))
            goHome(rec);
        Styles.PopBlueButton();
        ImGui.EndDisabled();
        if (ImGui.IsItemHovered(ImGuiHoveredFlags.AllowWhenDisabled))
            Ui.Tooltip(busy ?? (isCurrent
                ? "Teleport to your private house. Go inside to reset the timer."
                : $"Log in to {rec.Name} and teleport to their private house. Go inside to reset the timer."));
        ImGui.PopID();
    }

    private static void DrawStatus(HouseRisk r)
    {
        if (r.LastVisitUtc is not { } last)
        {
            Ui.DimmedText("Not tracked yet");
            Ui.DimmedText("visit once to start");
            return;
        }

        var daysAgo = TextFormat.DaysSince(last);
        var seen    = daysAgo == 0 ? "visited today" : $"visited {TextFormat.Plural(daysAgo, "day")} ago";
        if (r.DaysLeft <= 0)
        {
            Ui.RedText("Overdue, may be gone");
        }
        else
        {
            var left = (int)Math.Ceiling(r.DaysLeft);
            var text = $"Demolished in {TextFormat.Plural(left, "day")}";
            if (left <= 2) Ui.RedText(text);
            else Ui.GoldText(text);
        }
        Ui.DimmedText(seen);
    }
}
