using System;
using System.Collections.Generic;
using System.Numerics;
using Dalamud.Bindings.ImGui;
using Dalamud.Interface;
using Dalamud.Game.ClientState.Fates;
using Dalamud.Plugin.Services;

namespace HoliestFluffiness.Windows;

// Active FATEs in the current zone, opened with /fates. Clicking one flags it on the map.
// Inspired by VanillaPlus' Fate List Window (MidoriKami).
public sealed class FateListWindow : HfThemedWindow
{
    private enum SortBy { Time, Progress, Level, Name }

    private static readonly string[] SortNames = Enum.GetNames<SortBy>();

    private readonly Configuration    config;
    private readonly IFateTable       fateTable;
    private readonly ITextureProvider textureProvider;

    // Remaining-time colour thresholds (seconds): yellow at 05:00, red at 02:30.
    private const long  YellowSeconds = 300;
    private const long  RedSeconds    = 150;
    private const float IconSize      = 28f;

    // FATE handles wrap native pointers, so they are re-fetched each frame rather than cached
    private readonly List<IFate> fatesBuf = [];
    private readonly Comparison<IFate> fateComparer;

    public FateListWindow(Configuration config, IFateTable fateTable, ITextureProvider textureProvider)
        : base("Active FATEs##HFFates")
    {
        this.config          = config;
        this.fateTable       = fateTable;
        this.textureProvider = textureProvider;
        fateComparer         = CompareFates;

        Size          = new Vector2(440, 380);
        SizeCondition = ImGuiCond.FirstUseEver;
    }

    public override void Draw()
    {
        fatesBuf.Clear();
        foreach (var f in fateTable)
            if (f is { State: FateState.Running or FateState.Preparing })
                fatesBuf.Add(f);

        if (fatesBuf.Count == 0)
        {
            Ui.EmptyState("##fatesempty", "No active FATEs in this area.", ImGui.GetContentRegionAvail().Y);
            return;
        }

        DrawSort();

        ImGui.BeginChild("##fatelist", Vector2.Zero);
        fatesBuf.Sort(fateComparer);
        foreach (var fate in fatesBuf)
            DrawCard(fate);
        ImGui.EndChild();
    }

    private void DrawSort()
    {
        ImGui.Dummy(new Vector2(0, 2));
        ImGui.SetCursorPosX(ImGui.GetCursorPosX() + 8f);
        var sort = Widgets.Segmented("fatesort", SortNames, config.FateListSort);
        if (sort != config.FateListSort)
        {
            config.FateListSort        = sort;
            config.FateListSortFlipped = false;
            config.Save();
        }

        ImGui.SameLine();
        if (Widgets.IconButton("##fatesortflip", config.FateListSortFlipped ? FontAwesomeIcon.SortAmountUp : FontAwesomeIcon.SortAmountDown,
                new Vector2(30f, 0)))
        {
            config.FateListSortFlipped = !config.FateListSortFlipped;
            config.Save();
        }
        Ui.TooltipOnHover("Flip the order");
    }

    private void DrawCard(IFate fate)
    {
        var lineH = ImGui.GetTextLineHeight();
        ImGui.SetCursorPosX(ImGui.GetCursorPosX() + 8f);
        if (Widgets.Card($"##fate{fate.FateId}", lineH * 2f + 16f, false, out var min, out var max))
            GameActions.FlagOnMap(fate.Position);
        Ui.TooltipOnHover("Click to flag on the map.");

        var dl      = ImGui.GetWindowDrawList();
        var iconPos = new Vector2(min.X + 9f, min.Y + (max.Y - min.Y - IconSize) / 2f - 1f);
        dl.AddImage(textureProvider.GetFromGameIcon(fate.MapIconId).GetWrapOrEmpty().Handle, iconPos, iconPos + new Vector2(IconSize, IconSize));

        var (time, timeColour) = TimeLeft(fate);
        var percent = $"{fate.Progress}%";
        var textX   = iconPos.X + IconSize + 9f;
        var right   = max.X - 10f;
        var dim     = ImGui.GetColorU32(Theme.ColWhiteDim);
        var timeX   = right - ImGui.CalcTextSize(time).X;

        // Gold name = bonus EXP
        dl.AddText(new Vector2(textX, min.Y + 5f), ImGui.GetColorU32(fate.HasBonus ? Theme.ColGold : Theme.ColWhite),
            Widgets.Ellipsize(fate.Name.TextValue, timeX - textX - 10f));
        dl.AddText(new Vector2(timeX, min.Y + 5f), ImGui.GetColorU32(timeColour), time);
        dl.AddText(new Vector2(textX, min.Y + 6f + lineH), dim, fate.HasBonus ? $"Level {LevelLabel(fate)}, bonus EXP" : $"Level {LevelLabel(fate)}");
        dl.AddText(new Vector2(right - ImGui.CalcTextSize(percent).X, min.Y + 6f + lineH), dim, percent);

        // Progress along the bottom edge, red when it's nearly over
        var fill = fate.Progress >= 90 ? Theme.ColRed : Theme.ColGold;
        var barY = max.Y - 3f;
        dl.AddRectFilled(new Vector2(min.X, barY), max, ImGui.GetColorU32(fill with { W = 0.15f }), 2f, ImDrawFlags.RoundCornersBottom);
        if (fate.Progress > 0)
            dl.AddRectFilled(new Vector2(min.X, barY), new Vector2(min.X + (max.X - min.X) * Math.Min(1f, fate.Progress / 100f), max.Y),
                ImGui.GetColorU32(fill), 2f, ImDrawFlags.RoundCornersBottom);
    }

    private static bool IsPending(IFate fate) => fate.State == FateState.Preparing || fate.TimeRemaining <= 0;

    private static (string Text, Vector4 Colour) TimeLeft(IFate fate)
    {
        if (IsPending(fate)) return ("Pending", Theme.ColWhiteDim);

        var colour = fate.TimeRemaining <= RedSeconds    ? Theme.ColRed
                   : fate.TimeRemaining <= YellowSeconds ? Theme.ColWarning
                   : Theme.ColWhite;
        return (TimeSpan.FromSeconds(fate.TimeRemaining).ToString(@"mm\:ss"), colour);
    }

    // Each one starts the way you'd want it: ending soonest, furthest along, lowest level, A to Z
    private int CompareFates(IFate a, IFate b)
    {
        var cmp = (SortBy)config.FateListSort switch
        {
            SortBy.Progress => b.Progress.CompareTo(a.Progress),
            SortBy.Level    => a.Level.CompareTo(b.Level),
            SortBy.Name     => string.Compare(a.Name.TextValue, b.Name.TextValue, StringComparison.OrdinalIgnoreCase),
            _               => (IsPending(a), a.TimeRemaining).CompareTo((IsPending(b), b.TimeRemaining)),
        };
        if (config.FateListSortFlipped) cmp = -cmp;
        return cmp != 0 ? cmp : a.FateId.CompareTo(b.FateId); // or equal ones swap places every frame
    }

    private static string LevelLabel(IFate fate)
    {
        if (fate is { Level: 1, MaxLevel: 255 }) return "?";
        return fate.MaxLevel > fate.Level
            ? $"{fate.Level}-{fate.MaxLevel}"
            : $"{fate.Level}";
    }
}
