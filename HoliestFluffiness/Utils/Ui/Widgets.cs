using System;
using System.Numerics;
using Dalamud.Bindings.ImGui;
using Dalamud.Interface.Utility.Raii;

namespace HoliestFluffiness;

// Small composite controls used by more than one window
internal static class Widgets
{
    // A small "X" that only fires while Ctrl is held, so a stray click can't delete a row. Red while armed.
    internal static bool CtrlDeleteButton(string id, string what)
    {
        var armed = ImGui.GetIO().KeyCtrl;
        bool clicked;
        using (ImRaii.PushColor(ImGuiCol.Text, armed ? Theme.ColRed : Theme.ColWhiteDim))
            clicked = ImGui.SmallButton($"X##{id}");
        Ui.TooltipOnHover($"Hold Ctrl and click to delete {what}");
        return clicked && armed;
    }

    // A borderless panel glued to the right edge of the current window, same height, faded like the window
    // body. Call from inside the window's Draw. themedFrames also gives inputs the panel colour.
    internal static void AttachedPanel(string id, float width, Action drawContent, bool themedFrames = false)
    {
        var mainPos  = ImGui.GetWindowPos();
        var mainSize = ImGui.GetWindowSize();
        ImGui.SetNextWindowPos(new Vector2(mainPos.X + mainSize.X + 2, mainPos.Y), ImGuiCond.Always);
        ImGui.SetNextWindowSize(new Vector2(width, mainSize.Y), ImGuiCond.Always);

        const ImGuiWindowFlags flags =
            ImGuiWindowFlags.NoTitleBar      | ImGuiWindowFlags.NoResize | ImGuiWindowFlags.NoMove |
            ImGuiWindowFlags.NoSavedSettings | ImGuiWindowFlags.NoFocusOnAppearing;

        var custom = Theme.UseCustom;
        using (ImRaii.PushColor(ImGuiCol.WindowBg, Theme.Fade(custom ? Theme.ColSecondary : ImGui.GetStyle().Colors[(int)ImGuiCol.WindowBg]))
                     .Push(ImGuiCol.Text,          Theme.ColWhite,                 custom)
                     .Push(ImGuiCol.FrameBg,       Theme.ColPrimary,               custom && themedFrames)
                     .Push(ImGuiCol.ScrollbarBg,   Theme.Fade(Theme.ColHighlight), custom)
                     .Push(ImGuiCol.ScrollbarGrab, Theme.ColGoldSub,               custom))
        using (ImRaii.PushStyle(ImGuiStyleVar.WindowPadding, UiConst.PanelPadding))
        {
            if (ImGui.Begin(id, flags))
                drawContent();
            ImGui.End();
        }
    }

    // Opens a right-click menu with a dimmed title and a separator. The title is drawn as plain text, so
    // player names and note titles are never read as format strings. Call ImGui.EndPopup when true.
    internal static bool BeginContextMenu(string id, string title)
    {
        bool open;
        using (ImRaii.PushStyle(ImGuiStyleVar.WindowPadding, UiConst.MenuPadding))
            open = ImGui.BeginPopup(id);
        if (!open) return false;

        using (ImRaii.PushColor(ImGuiCol.Text, ImGui.GetStyle().Colors[(int)ImGuiCol.TextDisabled]))
            ImGui.TextUnformatted(title);
        ImGui.Separator();
        return true;
    }

    // One centred button of the standard dialog width, in the given style
    internal static bool CenteredButton(string label, UiScope style, float width = UiConst.DialogButtonWidth)
    {
        Ui.CenterCursorForWidth(width);
        using (style)
            return ImGui.Button(label, new Vector2(width, 0));
    }
}
