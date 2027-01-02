using System;
using System.Collections.Generic;
using System.Numerics;
using Dalamud.Bindings.ImGui;
using Dalamud.Interface;
using Dalamud.Interface.Utility.Raii;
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
    private const float IconSize      = 20f;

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
        using (ImRaii.PushStyle(ImGuiStyleVar.ItemSpacing, new Vector2(8f, 2f)))
        {
            foreach (var fate in fatesBuf)
                DrawRow(fate);
        }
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

    // One thin line each, with everything at a fixed spot so they line up like columns
    private void DrawRow(IFate fate)
    {
        ImGui.SetCursorPosX(ImGui.GetCursorPosX() + 8f);
        if (Widgets.Card($"##fate{fate.FateId}", ImGui.GetTextLineHeight() + 10f, false, out var min, out var max))
            GameActions.FlagOnMap(fate.Position);
        if (ImGui.IsItemHovered())
            Ui.Tooltip(fate.HasBonus ? "Bonus EXP. Click to flag on the map." : "Click to flag on the map.");

        var dl      = ImGui.GetWindowDrawList();
        var textY   = min.Y + 4f;
        var iconPos = new Vector2(min.X + 6f, (min.Y + max.Y - IconSize) / 2f - 1f);
        dl.AddImage(textureProvider.GetFromGameIcon(fate.MapIconId).GetWrapOrEmpty().Handle, iconPos, iconPos + new Vector2(IconSize, IconSize));

        var (time, timeColour) = TimeLeft(fate);
        var percent  = $"{fate.Progress}%";
        var dim      = ImGui.GetColorU32(Theme.ColWhiteDim);
        var levelX   = iconPos.X + IconSize + 8f;
        var nameX    = levelX + ImGui.CalcTextSize("100-100").X + 8f;
        var right    = max.X - 10f;
        var percentR = right - ImGui.CalcTextSize("Pending").X - 14f;
        var nameEnd  = percentR - ImGui.CalcTextSize("100%").X - 10f;

        // Gold name = bonus EXP
        dl.AddText(new Vector2(levelX, textY), dim, LevelLabel(fate));
        dl.AddText(new Vector2(nameX, textY), ImGui.GetColorU32(fate.HasBonus ? Theme.ColGold : Theme.ColWhite),
            Widgets.Ellipsize(fate.Name.TextValue, nameEnd - nameX));
        dl.AddText(new Vector2(percentR - ImGui.CalcTextSize(percent).X, textY), dim, percent);
        dl.AddText(new Vector2(right - ImGui.CalcTextSize(time).X, textY), ImGui.GetColorU32(timeColour), time);

        // Progress along the bottom edge, red when it's nearly over
        if (fate.Progress == 0) return;
        var end = new Vector2(min.X + (max.X - min.X) * Math.Min(1f, fate.Progress / 100f), max.Y);
        dl.AddRectFilled(new Vector2(min.X, max.Y - 2f), end, ImGui.GetColorU32(fate.Progress >= 90 ? Theme.ColRed : Theme.ColGold), 1f);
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
