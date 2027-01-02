using System.Numerics;

namespace HoliestFluffiness;

// Shared UI sizes, unscaled (multiply by ImGuiHelpers.GlobalScale where a size is not already scaled by ImGui)
internal static class UiConst
{
    internal const float Rounding = 4f;

    internal static readonly Vector2 PopupPadding = new(16, 12); // centred popups
    internal static readonly Vector2 PanelPadding = new(10, 10); // side panels attached to a window
    internal static readonly Vector2 MenuPadding  = new(8, 6);   // right-click menus
    internal static readonly Vector2 CellPadding  = new(8, 5);   // tables
    internal static readonly Vector2 CompactCellPadding = new(8, 2); // tables with lots of rows to scan

    internal const float DialogButtonWidth = 80f;                // OK / Cancel rows
}
