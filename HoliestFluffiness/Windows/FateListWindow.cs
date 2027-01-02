using System;
using System.Collections.Generic;
using System.Numerics;
using Dalamud.Bindings.ImGui;
using Dalamud.Interface.Utility.Raii;
using Dalamud.Game.ClientState.Fates;
using Dalamud.Plugin.Services;

namespace HoliestFluffiness.Windows;

// Active FATEs in the current zone, opened with /fates. Clicking one flags it on the map.
// Inspired by VanillaPlus' Fate List Window (MidoriKami).
public sealed class FateListWindow : HfThemedWindow
{
    private readonly IFateTable            fateTable;
    private readonly ITextureProvider      textureProvider;
    private readonly TableColumn<IFate>[]  columns;

    // Remaining-time colour thresholds (seconds): yellow at 05:00, red at 02:30.
    private const long  YellowSeconds = 300;
    private const long  RedSeconds    = 150;
    private const float IconSize      = 18f;

    public FateListWindow(IFateTable fateTable, ITextureProvider textureProvider)
        : base("Active FATEs##HFFates")
    {
        this.fateTable       = fateTable;
        this.textureProvider = textureProvider;

        columns =
        [
            new("Name", 0, ImGuiTableColumnFlags.WidthStretch | ImGuiTableColumnFlags.NoHide, 3f, f => f.Name.TextValue, WithProgress(DrawName)),
            new("Level", 1, ImGuiTableColumnFlags.WidthStretch, 0.7f, f => f.Level, WithProgress(f => Ui.DimmedText(LevelLabel(f)))),
            new("Progress", 2, ImGuiTableColumnFlags.WidthStretch | ImGuiTableColumnFlags.PreferSortDescending, 0.9f, f => f.Progress,
                WithProgress(f => Ui.DimmedText($"{f.Progress}%"))),
            // Pending ones have no time yet, so they go last
            new("Time", 3, ImGuiTableColumnFlags.WidthStretch | ImGuiTableColumnFlags.DefaultSort, 0.8f,
                f => IsPending(f) ? long.MaxValue : f.TimeRemaining, WithProgress(DrawTime)),
        ];

        Size          = new Vector2(440, 380);
        SizeCondition = ImGuiCond.FirstUseEver;
    }

    protected override void DrawContent()
    {
        // FATE handles wrap native pointers, so they are re-fetched each frame rather than cached
        List<IFate> fates = [];
        foreach (var f in fateTable)
            if (f is { State: FateState.Running or FateState.Preparing })
                fates.Add(f);

        if (fates.Count == 0)
        {
            Ui.EmptyState("##fatesempty", "No active FATEs in this area.", ImGui.GetContentRegionAvail().Y);
            return;
        }

        ConfigTable.DrawDataTable("##fatelist", columns, ref fates, f => f.FateId);
    }

    // Fills the row like a progress bar, red when it's nearly over. Every cell draws the whole bar and its own
    // clipping cuts it to size, so it survives hidden and reordered columns.
    private static Action<IFate> WithProgress(Action<IFate> drawCell) => fate =>
    {
        if (fate.Progress > 0)
        {
            var row   = ImGuiP.GetCurrentTable().InnerClipRect;
            var top   = ImGui.GetCursorScreenPos().Y - UiConst.CellPadding.Y;
            var right = row.Min.X + (row.Max.X - row.Min.X) * Math.Min(1f, fate.Progress / 100f);
            ImGui.GetWindowDrawList().AddRectFilled(new Vector2(row.Min.X, top),
                new Vector2(right, top + ImGui.GetTextLineHeight() + UiConst.CellPadding.Y * 2f),
                ImGui.GetColorU32((fate.Progress >= 90 ? Theme.ColRed : Theme.ColGold) with { W = 0.2f }));
        }
        drawCell(fate);
    };

    private void DrawName(IFate fate)
    {
        var pos = ImGui.GetCursorScreenPos();
        using (ImRaii.PushColor(ImGuiCol.HeaderHovered, Theme.ColGoldSub).Push(ImGuiCol.HeaderActive, Theme.ColGoldMid))
        {
            if (ImGui.Selectable($"##fate{fate.FateId}", false, ImGuiSelectableFlags.SpanAllColumns))
                GameActions.FlagOnMap(fate.Position);
        }
        Ui.TooltipOnHover(fate.HasBonus ? "Bonus EXP. Click to flag on the map." : "Click to flag on the map.");

        var iconPos = new Vector2(pos.X, pos.Y + (ImGui.GetTextLineHeight() - IconSize) / 2f);
        ImGui.GetWindowDrawList().AddImage(textureProvider.GetFromGameIcon(fate.MapIconId).GetWrapOrEmpty().Handle, iconPos, iconPos + new Vector2(IconSize, IconSize));

        // Gold name = bonus EXP
        ImGui.SetCursorScreenPos(new Vector2(pos.X + IconSize + 6f, pos.Y));
        Ui.ColoredText(fate.HasBonus ? Theme.ColGold : Theme.ColWhite, fate.Name.TextValue);
    }

    private static void DrawTime(IFate fate)
    {
        var (text, colour) = TimeLeft(fate);
        Ui.ColoredText(colour, text);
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

    private static string LevelLabel(IFate fate)
    {
        if (fate is { Level: 1, MaxLevel: 255 }) return "?";
        return fate.MaxLevel > fate.Level
            ? $"{fate.Level}-{fate.MaxLevel}"
            : $"{fate.Level}";
    }
}
