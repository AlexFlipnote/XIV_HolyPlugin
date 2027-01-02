using System;
using System.Collections.Generic;
using System.Numerics;
using Dalamud.Bindings.ImGui;
using Dalamud.Interface;
using Dalamud.Interface.Utility.Raii;

namespace HoliestFluffiness;

// Small composite controls used by more than one window
internal static class Widgets
{
    // A trash can that only fires while Ctrl is held, so a stray click can't delete a row. Red while armed.
    internal static bool CtrlDeleteButton(string id, string what)
    {
        var armed = ImGui.GetIO().KeyCtrl;
        return RowIcon(id, FontAwesomeIcon.Trash, $"Hold Ctrl and click to delete {what}", armed ? Theme.ColRed : null) && armed;
    }

    // A bare icon no taller than a line of text, for the actions at the end of a row
    internal static bool RowIcon(string id, FontAwesomeIcon icon, string tooltip, Vector4? colour = null)
    {
        bool clicked;
        using (ImRaii.PushColor(ImGuiCol.Button, Vector4.Zero).Push(ImGuiCol.ButtonHovered, Theme.ColGreyHov).Push(ImGuiCol.ButtonActive, Theme.ColGreyAct))
            clicked = ImGui.Button($"##{id}", new Vector2(24f, ImGui.GetTextLineHeight()));
        var hovered = ImGui.IsItemHovered();
        Icon(ImGui.GetWindowDrawList(), icon, (ImGui.GetItemRectMin() + ImGui.GetItemRectMax()) / 2f,
            colour ?? (hovered ? Theme.ColWhite : Theme.ColWhiteDim), 0.8f);
        if (hovered) Ui.Tooltip(tooltip);
        return clicked;
    }

    private const float ButtonIconWidth = 20f;

    // An icon followed by the text, in whatever button style is pushed
    internal static bool Button(FontAwesomeIcon icon, string label, float width = 0f)
    {
        var (text, id) = SplitLabel(label);
        var clicked = ImGui.Button($"##{id}", new Vector2(width == 0f ? ButtonWidth(label) : width, 0));
        var min     = ImGui.GetItemRectMin();
        var max     = ImGui.GetItemRectMax();
        var colour  = ImGui.GetStyle().Colors[(int)ImGuiCol.Text];
        var textW   = ImGui.CalcTextSize(text).X;
        var x       = min.X + (max.X - min.X - textW - ButtonIconWidth) / 2f;
        var dl      = ImGui.GetWindowDrawList();
        Icon(dl, icon, new Vector2(x + 7f, (min.Y + max.Y) / 2f), colour, 0.8f);
        dl.AddText(new Vector2(x + ButtonIconWidth, (min.Y + max.Y - ImGui.GetTextLineHeight()) / 2f), ImGui.GetColorU32(colour), text);
        return clicked;
    }

    internal static float ButtonWidth(string label) =>
        ImGui.CalcTextSize(SplitLabel(label).Text).X + ButtonIconWidth + ImGui.GetStyle().FramePadding.X * 2f;

    private static (string Text, string Id) SplitLabel(string label)
    {
        var at = label.IndexOf("##", StringComparison.Ordinal);
        return at < 0 ? (label, label) : (label[..at], label[(at + 2)..]);
    }

    // Stays on the line while the next item fits, or starts a new one
    internal static void FlowLine(float nextWidth, float gap)
    {
        ImGui.SameLine(0, gap);
        if (ImGui.GetContentRegionAvail().X < nextWidth) ImGui.NewLine();
    }

    private static readonly Dictionary<string, bool> foldouts = [];

    // Remembers by itself whether it's open, until the plugin reloads
    internal static bool Foldout(string id, string title, bool defaultOpen, string? note = null, Vector4? colour = null, float inset = 0f)
    {
        var open = foldouts.GetValueOrDefault(id, defaultOpen);
        Foldout(id, title, ref open, note, colour, inset);
        foldouts[id] = open;
        return open;
    }

    // Same look as a feature row in the settings. The click area is the last item, so a tooltip can follow.
    internal static bool Foldout(string id, string title, ref bool open, string? note = null, Vector4? colour = null, float inset = 0f)
    {
        var height = ImGui.GetTextLineHeight() + 10f;
        bool clicked;
        using (ImRaii.PushColor(ImGuiCol.Button, Theme.Fade(Theme.ColCard)).Push(ImGuiCol.ButtonHovered, Theme.ColCardHov).Push(ImGuiCol.ButtonActive, Theme.ColCardHov))
            clicked = ImGui.Button($"##{id}", new Vector2(MathF.Max(80f, ImGui.GetContentRegionAvail().X - inset), height));
        if (clicked) open = !open;

        var min = ImGui.GetItemRectMin();
        var dl  = ImGui.GetWindowDrawList();
        Icon(dl, open ? FontAwesomeIcon.ChevronDown : FontAwesomeIcon.ChevronRight, min + new Vector2(14f, height / 2f), Theme.ColWhiteDim, 0.7f);
        dl.AddText(min + new Vector2(28f, 5f), ImGui.GetColorU32(colour ?? Theme.ColWhite), title);
        if (note != null)
            dl.AddText(new Vector2(ImGui.GetItemRectMax().X - ImGui.CalcTextSize(note).X - 10f, min.Y + 5f), ImGui.GetColorU32(Theme.ColWhiteDim), note);
        return open;
    }

    // Samples at or below zero leave a gap when gaps is on, markGaps paints them red
    internal static void Graph(float[] data, float low, float high, Vector2 size, string unit, bool gaps = false, bool markGaps = false)
    {
        size = Vector2.Max(size, new Vector2(20f, 12f));
        ImGui.Dummy(size);
        var min     = ImGui.GetItemRectMin();
        var max     = ImGui.GetItemRectMax();
        var hovered = ImGui.IsItemHovered();
        var dl      = ImGui.GetWindowDrawList();
        dl.AddRectFilled(min, max, ImGui.GetColorU32(Theme.Fade(Theme.ColInput)), UiConst.Rounding);
        if (data.Length < 2 || high <= low) return;

        var line  = ImGui.GetColorU32(Theme.ColPlot);
        var fill  = ImGui.GetColorU32(Theme.ColPlot with { W = 0.15f });
        var gap   = ImGui.GetColorU32(Theme.ColRed with { W = 0.6f });
        var step  = (size.X - 8f) / (data.Length - 1);
        var floor = max.Y - 3f;

        Vector2 At(int i) => new(min.X + 4f + step * i, floor - Math.Clamp((data[i] - low) / (high - low), 0f, 1f) * (size.Y - 6f));
        bool IsGap(int i) => gaps && data[i] <= 0f;

        for (var i = 0; i < data.Length; i++)
        {
            var point = At(i);
            if (IsGap(i))
            {
                if (markGaps) dl.AddLine(new Vector2(point.X, min.Y + 3f), new Vector2(point.X, floor), gap, 2f);
                continue;
            }
            if (i == 0 || IsGap(i - 1)) continue;
            var previous = At(i - 1);
            dl.AddQuadFilled(previous, point, new Vector2(point.X, floor), new Vector2(previous.X, floor), fill);
            dl.AddLine(previous, point, line, 1.5f);
        }

        if (!hovered) return;
        var at   = Math.Clamp((int)MathF.Round((ImGui.GetMousePos().X - min.X - 4f) / step), 0, data.Length - 1);
        var spot = At(at);
        dl.AddLine(new Vector2(spot.X, min.Y + 3f), new Vector2(spot.X, floor), ImGui.GetColorU32(Theme.ColWhiteDim));
        if (!IsGap(at)) dl.AddCircleFilled(spot, 3f, line);
        Ui.Tooltip(!IsGap(at) ? $"{data[at]:0.#} {unit}".TrimEnd() : markGaps ? "Timed out" : "No data");
    }

    // A borderless panel glued to the right edge of the current window, same height, faded like the window
    // body. Call from inside the window's Draw.
    internal static void AttachedPanel(string id, float width, Action drawContent)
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

    // A text box with a magnifier in it. invalid turns the border red, trailing leaves room inside the frame for a button.
    internal static bool SearchField(string id, string hint, ref string text, float width, int maxLength = 64, bool invalid = false, float trailing = 0f)
    {
        if (width <= 0f) width = ImGui.GetContentRegionAvail().X;
        var min = ImGui.GetCursorScreenPos();
        var max = min + new Vector2(width, ImGui.GetFrameHeight());
        var dl  = ImGui.GetWindowDrawList();
        dl.AddRectFilled(min, max, ImGui.GetColorU32(Theme.ColInput), UiConst.Rounding);
        dl.AddRect(min, max, ImGui.GetColorU32(invalid ? Theme.ColRed : Theme.ColInputBorder), UiConst.Rounding);

        // The input itself is see-through, or the frame would stop where the text does
        bool changed;
        ImGui.SetNextItemWidth(width - trailing);
        using (ImRaii.PushColor(ImGuiCol.FrameBg, Vector4.Zero).Push(ImGuiCol.FrameBgHovered, Vector4.Zero).Push(ImGuiCol.FrameBgActive, Vector4.Zero))
        using (ImRaii.PushStyle(ImGuiStyleVar.FramePadding, new Vector2(26f, ImGui.GetStyle().FramePadding.Y)).Push(ImGuiStyleVar.FrameBorderSize, 0f))
            changed = ImGui.InputTextWithHint(id, hint, ref text, maxLength);

        Icon(dl, FontAwesomeIcon.Search, new Vector2(min.X + 13f, (min.Y + max.Y) / 2f), Theme.ColWhiteDim, 0.75f);
        return changed;
    }

    // Same frame as the search box, with a small chevron instead of ImGui's arrow block
    internal static void Dropdown(string id, string preview, float width, Action drawItems)
    {
        if (width <= 0f) width = ImGui.GetContentRegionAvail().X;
        var centre = ImGui.GetCursorScreenPos() + new Vector2(width - 13f, ImGui.GetFrameHeight() / 2f);
        var dl     = ImGui.GetWindowDrawList(); // before BeginCombo, which switches to the popup

        ImGui.SetNextItemWidth(width);
        using var style = Styles.GoldCombo();
        var open = ImGui.BeginCombo(id, Ellipsize(preview, width - 32f), ImGuiComboFlags.NoArrowButton);
        Icon(dl, FontAwesomeIcon.ChevronDown, centre, Theme.ColWhiteDim, 0.7f);
        if (!open) return;
        drawItems();
        ImGui.EndCombo();
    }

    // Gold fill with the label outlined on top, so it reads over both halves
    internal static void Bar(float fraction, Vector2 size, string label)
    {
        var pos = ImGui.GetCursorScreenPos();
        using (ImRaii.PushColor(ImGuiCol.PlotHistogram, Theme.ColGold, Theme.UseCustom)
                     .Push(ImGuiCol.FrameBg, Theme.ColGoldSub, Theme.UseCustom))
            ImGui.ProgressBar(fraction, size, "");

        OverlayDraw.DrawTextShadowed(ImGui.GetWindowDrawList(), label, pos + (size - ImGui.CalcTextSize(label)) / 2f, 2);
    }

    // A row of buttons where one is picked. Wraps when the window is too narrow.
    internal static int Segmented(string id, string[] names, int selected)
    {
        var padX = ImGui.GetStyle().FramePadding.X;
        using var style = ImRaii.PushStyle(ImGuiStyleVar.ItemSpacing, new Vector2(2f, ImGui.GetStyle().ItemSpacing.Y))
            .Push(ImGuiStyleVar.FrameRounding, UiConst.Rounding);
        for (var i = 0; i < names.Length; i++)
        {
            var width = ImGui.CalcTextSize(names[i]).X + padX * 2f + 6f;
            if (i > 0) FlowLine(width, 2f);
            using (i == selected ? Styles.GoldButton() : Styles.GreyButton())
            {
                if (ImGui.Button($"{names[i]}##{id}", new Vector2(width, 0)))
                    selected = i;
            }
        }
        return selected;
    }

    internal static float SegmentedWidth(string[] names)
    {
        var width = 0f;
        foreach (var name in names) width += ImGui.CalcTextSize(name).X + ImGui.GetStyle().FramePadding.X * 2f + 8f;
        return width;
    }

    // Takes its colours from whatever button style is pushed
    internal static bool IconButton(string id, FontAwesomeIcon icon, Vector2 size)
    {
        var clicked = ImGui.Button(id, size);
        Icon(ImGui.GetWindowDrawList(), icon, (ImGui.GetItemRectMin() + ImGui.GetItemRectMax()) / 2f,
            ImGui.GetStyle().Colors[(int)ImGuiCol.Text], 0.85f);
        return clicked;
    }

    // A big number over what it means, in a sunken box
    internal static void Tile(string value, string label, float width)
    {
        float valueH;
        using (Ui.TitleFont?.Push()) valueH = ImGui.GetTextLineHeight();
        ImGui.Dummy(new Vector2(width, valueH + ImGui.GetTextLineHeight() + 12f));

        var min = ImGui.GetItemRectMin();
        var max = ImGui.GetItemRectMax();
        var dl  = ImGui.GetWindowDrawList();
        dl.AddRectFilled(min, max, ImGui.GetColorU32(Theme.Fade(Theme.ColWell)), UiConst.Rounding);
        using (Ui.TitleFont?.Push())
            dl.AddText(new Vector2(min.X + (width - ImGui.CalcTextSize(value).X) / 2f, min.Y + 5f), ImGui.GetColorU32(Theme.ColGold), value);
        dl.AddText(new Vector2(min.X + (width - ImGui.CalcTextSize(label).X) / 2f, min.Y + 6f + valueH), ImGui.GetColorU32(Theme.ColWhiteDim), label);
    }

    // The background of a list entry and its click area in one. What's drawn on it goes through the draw list,
    // so clicks always land on the card.
    internal static bool Card(string id, float height, bool selected, out Vector2 min, out Vector2 max, float reserveRight = 0f)
    {
        bool clicked;
        using (ImRaii.PushColor(ImGuiCol.Button, Vector4.Zero).Push(ImGuiCol.ButtonHovered, Vector4.Zero).Push(ImGuiCol.ButtonActive, Vector4.Zero))
            clicked = ImGui.Button(id, new Vector2(MathF.Max(80f, ImGui.GetContentRegionAvail().X - 8f - reserveRight), height));

        min = ImGui.GetItemRectMin();
        max = ImGui.GetItemRectMax() + new Vector2(reserveRight, 0);
        var dl = ImGui.GetWindowDrawList();
        dl.AddRectFilled(min, max, ImGui.GetColorU32(Theme.Fade(ImGui.IsItemHovered() ? Theme.ColCardHov : Theme.ColCard)), UiConst.Rounding);
        if (selected)
            dl.AddRectFilled(min, max, ImGui.GetColorU32(Theme.ColGoldSub), UiConst.Rounding);
        return clicked;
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
