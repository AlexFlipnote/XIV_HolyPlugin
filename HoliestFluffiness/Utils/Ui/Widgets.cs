using System;
using System.Numerics;
using Dalamud.Bindings.ImGui;
using Dalamud.Interface;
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

    internal static readonly Vector2 SwitchSize = new(30f, 16f);

    // For turning a whole feature on, where a checkbox is for an option inside one. True when clicked.
    internal static bool Switch(string id, bool on)
    {
        bool clicked;
        using (ImRaii.PushColor(ImGuiCol.Button, Vector4.Zero).Push(ImGuiCol.ButtonHovered, Vector4.Zero).Push(ImGuiCol.ButtonActive, Vector4.Zero))
            clicked = ImGui.Button(id, SwitchSize);

        var min    = ImGui.GetItemRectMin();
        var radius = SwitchSize.Y / 2f;
        var track  = on ? Theme.ColSwitchOn : ImGui.IsItemHovered() ? Theme.ColGreyAct : Theme.ColSwitchOff;
        var dl     = ImGui.GetWindowDrawList();
        dl.AddRectFilled(min, min + SwitchSize, ImGui.GetColorU32(track), radius);
        dl.AddCircleFilled(new Vector2(on ? min.X + SwitchSize.X - radius : min.X + radius, min.Y + radius), radius - 3f,
            ImGui.GetColorU32(on ? Theme.ColHighlight : Theme.ColWhite));
        return clicked;
    }

    // A Font Awesome icon centred on a point, sized relative to the text
    internal static void Icon(ImDrawListPtr dl, FontAwesomeIcon icon, Vector2 centre, Vector4 colour, float scale = 1f)
    {
        var size  = ImGui.GetFontSize() * scale;
        var glyph = icon.ToIconString();
        ImGui.PushFont(UiBuilder.IconFont);
        var extent = ImGui.CalcTextSize(glyph) * (size / ImGui.GetFontSize());
        ImGui.PopFont();
        dl.AddText(UiBuilder.IconFont, size, centre - extent / 2f, ImGui.GetColorU32(colour), glyph);
    }

    // The same string back when it fits, so callers can tell whether it was cut
    internal static string Ellipsize(string text, float width)
    {
        if (ImGui.CalcTextSize(text).X <= width) return text;
        int low = 0, high = text.Length;
        while (low < high)
        {
            var mid = (low + high + 1) / 2;
            if (ImGui.CalcTextSize(text[..mid] + "...").X <= width) low = mid;
            else high = mid - 1;
        }
        return text[..low].TrimEnd() + "...";
    }

    internal static void WrappedTooltip(string text)
    {
        ImGui.BeginTooltip();
        ImGui.PushTextWrapPos(ImGui.GetFontSize() * 24f);
        ImGui.TextUnformatted(text);
        ImGui.PopTextWrapPos();
        ImGui.EndTooltip();
    }
}
