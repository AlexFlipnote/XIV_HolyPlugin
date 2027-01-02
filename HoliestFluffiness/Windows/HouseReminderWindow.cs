using System;
using System.Collections.Generic;
using System.Numerics;
using Dalamud.Bindings.ImGui;
using HoliestFluffiness.Handlers;

namespace HoliestFluffiness.Windows;

// Lists characters whose private estate is close to auto-demolition, each with a button that logs in
// and heads home. Rows drop off live as each house is entered; once none are left it says so.
public sealed class HouseReminderWindow : HfPopupWindow
{
    private const float ContentWidth = 460f;
    private const float ButtonWidth  = 90f;
    private const float StatusWidth  = 150f;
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

    // Centred the first time only; after that ImGui remembers where it was left
    protected override ImGuiCond CenterCondition => ImGuiCond.FirstUseEver;

    // Made up houses from /hdebug, null when it's the real thing
    private IReadOnlyList<HouseRisk>? preview;

    internal bool IsPreview => preview != null;
    internal void Preview(IReadOnlyList<HouseRisk>? risks) => preview = risks;

    private void CloseReminder()
    {
        if (preview != null) preview = null;
        else handler.Close();
    }

    public override void PreOpenCheck() => IsOpen = preview != null || handler.IsOpen;

    protected override void DrawContent()
    {
        var risks = preview ?? handler.GetAtRisk();
        if (risks.Count == 0) DrawAllSafe();
        else DrawRisks(risks);
    }

    private void DrawAllSafe()
    {
        Ui.Title("Everyone is safe!", Theme.ColGreen);
        Ui.DimmedText("Every private house has been visited recently.");
        Ui.DimmedText("Nothing is at risk of being demolished.");
        ImGui.Dummy(new Vector2(ContentWidth, 4));

        if (Widgets.CenteredButton("OK", Styles.GreenButton()))
            CloseReminder();
    }

    private void DrawRisks(IReadOnlyList<HouseRisk> risks)
    {
        Ui.Title(risks.Count == 1 ? "1 house needs a visit" : $"{risks.Count} houses need a visit");
        ImGui.PushTextWrapPos(ImGui.GetCursorPosX() + ContentWidth);
        Ui.DimmedTextWrapped($"A private house is demolished after {HouseReminderHandler.DemolitionDays} days " +
            "without its owner going inside. Entering the house resets the timer.");
        ImGui.PopTextWrapPos();
        ImGui.Dummy(new Vector2(0, 4));

        var busy       = preview != null ? "Just a preview, this house isn't real." : busyReason();
        var currentKey = currentCharacterKey();
        var rowH       = ImGui.GetTextLineHeight() * 2 + 16f;
        var scroll     = risks.Count > MaxRowsShown;
        if (scroll) ImGui.BeginChild("##hfhouserisks", new Vector2(ContentWidth, (rowH + ImGui.GetStyle().ItemSpacing.Y) * MaxRowsShown), false);

        var width = scroll ? ContentWidth - ImGui.GetStyle().ScrollbarSize : ContentWidth;
        foreach (var r in risks)
            DrawRow(r, currentKey, busy, new Vector2(width, rowH));

        if (scroll) ImGui.EndChild();

        ImGui.Dummy(new Vector2(ContentWidth, 4));
        if (Widgets.CenteredButton("Later", Styles.GreyButton()))
            CloseReminder();
        Ui.TooltipOnHover("Close the reminder. It comes back on the next game start, or from the Housing settings.");
    }

    private void DrawRow(HouseRisk r, string? currentKey, string? busy, Vector2 size)
    {
        var rec       = r.Character;
        var isCurrent = rec.Key == currentKey;
        var min       = ImGui.GetCursorScreenPos();
        var lineH     = ImGui.GetTextLineHeight();
        var dl        = ImGui.GetWindowDrawList();
        dl.AddRectFilled(min, min + size, ImGui.GetColorU32(Theme.Fade(Theme.ColCard)), UiConst.Rounding);

        var (status, colour, seen) = Status(r);
        var statusX = min.X + size.X - ButtonWidth - StatusWidth - 10f;
        var room    = statusX - min.X - 20f;
        var name    = isCurrent ? $"{rec.Name} @ {rec.World} (you)" : $"{rec.Name} @ {rec.World}";
        var dim     = ImGui.GetColorU32(Theme.ColWhiteDim);
        dl.AddText(new Vector2(min.X + 10f, min.Y + 7f), ImGui.GetColorU32(Theme.ColWhite), Widgets.Ellipsize(name, room));
        dl.AddText(new Vector2(min.X + 10f, min.Y + 9f + lineH), dim, Widgets.Ellipsize(r.House, room));
        dl.AddText(new Vector2(statusX, min.Y + 7f), ImGui.GetColorU32(colour), status);
        dl.AddText(new Vector2(statusX, min.Y + 9f + lineH), dim, seen);

        ImGui.Dummy(size);
        var next = ImGui.GetCursorScreenPos();
        ImGui.SetCursorScreenPos(new Vector2(min.X + size.X - ButtonWidth - 10f, min.Y + (size.Y - ImGui.GetFrameHeight()) / 2f));
        ImGui.PushID(rec.Key);
        ImGui.BeginDisabled(busy != null);
        using (Styles.PrimaryButton())
        {
            if (ImGui.Button(isCurrent ? "Go home" : "Log in", new Vector2(ButtonWidth, 0)))
                goHome(rec);
        }
        ImGui.EndDisabled();
        if (ImGui.IsItemHovered(ImGuiHoveredFlags.AllowWhenDisabled))
            Ui.Tooltip(busy ?? (isCurrent
                ? "Teleport to your private house. Go inside to reset the timer."
                : $"Log in to {rec.Name} and teleport to their private house. Go inside to reset the timer."));
        ImGui.PopID();
        ImGui.SetCursorScreenPos(next);
    }

    private static (string Text, Vector4 Colour, string Seen) Status(HouseRisk r)
    {
        if (r.LastVisitUtc is not { } last) return ("Not tracked yet", Theme.ColWhiteDim, "visit once to start");

        var daysAgo = TextFormat.DaysSince(last);
        var seen    = daysAgo == 0 ? "visited today" : $"visited {TextFormat.Plural(daysAgo, "day")} ago";
        if (r.DaysLeft <= 0) return ("Overdue, may be gone", Theme.ColRed, seen);

        var left = (int)Math.Ceiling(r.DaysLeft);
        return ($"Demolished in {TextFormat.Plural(left, "day")}", left <= 2 ? Theme.ColRed : Theme.ColWarning, seen);
    }
}
