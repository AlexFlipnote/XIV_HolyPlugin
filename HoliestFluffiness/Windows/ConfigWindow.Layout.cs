using System;
using System.Numerics;
using Dalamud.Bindings.ImGui;
using Dalamud.Interface.Utility.Raii;

namespace HoliestFluffiness.Windows;

public partial class ConfigWindow
{
    // ── Resize grip ───────────────────────────────────────────────────────────

    private void DrawResizeGrip()
    {
        if (!Theme.UseCustom) return; // default theme keeps ImGui's own resize grip
        const float gripSize = 15f;
        var winPos  = ImGui.GetWindowPos();
        var winSize = ImGui.GetWindowSize();
        var corner  = winPos + winSize;
        var mouse   = ImGui.GetMousePos();

        bool hovered = mouse.X >= corner.X - gripSize && mouse.X <= corner.X &&
                       mouse.Y >= corner.Y - gripSize && mouse.Y <= corner.Y;
        bool active  = hovered && ImGui.IsMouseDown(ImGuiMouseButton.Left);
        var col = ImGui.GetColorU32(active ? Theme.ColGold : hovered ? Theme.ColGoldMid : Theme.ColGoldSub);

        var p1 = corner;
        var p2 = corner with { X = corner.X - gripSize };
        var p3 = corner with { Y = corner.Y - gripSize };

        // Children always paint on top of the parent's draw list, so an overlay child added after them is
        // needed to draw above the panes while staying scoped to this window (not the foreground list).
        ImGui.SetCursorScreenPos(corner - new Vector2(gripSize, gripSize));
        using (ImRaii.PushColor(ImGuiCol.ChildBg, Vector4.Zero))
        {
            ImGui.BeginChild("##resizegrip", new Vector2(gripSize, gripSize), false,
                ImGuiWindowFlags.NoInputs | ImGuiWindowFlags.NoScrollbar | ImGuiWindowFlags.NoScrollWithMouse | ImGuiWindowFlags.NoNav);
            ImGui.GetWindowDrawList().AddTriangleFilled(p1, p2, p3, col);
            ImGui.EndChild();
        }
    }

    // ── Section helpers ───────────────────────────────────────────────────────

    private void BeginSection(string title, string? desc = null, Action? afterTitle = null, string? id = null, bool filter = false)
    {
        rowsSeen = rowsShown = rowsOn = 0;
        filterable = filter;

        // Only for a per-section scroll position. ##main already paints the faded ChildBg, so this stays
        // transparent or the two layers stack more opaque.
        ImGui.PushStyleColor(ImGuiCol.ChildBg, Vector4.Zero);
        ImGui.BeginChild((id ?? title) + "##sec",new Vector2(0, 0), false);

        ImGui.Dummy(new Vector2(0, 6));
        ImGui.SetCursorPosX(ImGui.GetCursorPosX() + 8f);
        using (ImRaii.PushColor(ImGuiCol.Text, Theme.ColGold, Theme.UseCustom))
        {
            using (titleFont?.Push())
                ImGui.TextUnformatted(title);
            if (afterTitle != null) { ImGui.SameLine(); afterTitle(); }
        }
        if (filter) DrawFeatureFilter();
        if (desc != null)
        {
            ImGui.SetCursorPosX(ImGui.GetCursorPosX() + 8f);
            DimWrapped(desc);
        }
        ImGui.Dummy(new Vector2(0, 2));
    }

    private void EndSection(float bottomPadding = 0)
    {
        if (rowsSeen > 0) featuresOn[currentDrawSection] = rowsOn;
        if (rowsSeen > 0 && rowsShown == 0)
        {
            SectionRow();
            Ui.DimmedText($"Nothing on this page is {(featureFilter == FeatureFilter.On ? "on" : "off")}.");
        }
        if (bottomPadding > 0)
            ImGui.Dummy(new Vector2(0, bottomPadding));
        ImGui.EndChild();
        ImGui.PopStyleColor();
    }

    private static void SectionRow() =>
        ImGui.SetCursorPosX(ImGui.GetCursorPosX() + 8f);

    private static void RowGap(float gap = 4)
    {
        ImGui.Dummy(new Vector2(0, gap));
        SectionRow();
    }
}
