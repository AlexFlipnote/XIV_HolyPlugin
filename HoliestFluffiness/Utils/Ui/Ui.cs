using System.Numerics;
using Dalamud.Bindings.ImGui;
using Dalamud.Interface.ManagedFontAtlas;

namespace HoliestFluffiness;

// Small ImGui helpers: coloured text, safe tooltips, layout nudges
internal static class Ui
{
    // TextUnformatted, so player and FC names are never read as format strings
    internal static void ColoredText(Vector4 color, string text)
    {
        ImGui.PushStyleColor(ImGuiCol.Text, color);
        ImGui.TextUnformatted(text);
        ImGui.PopStyleColor();
    }

    internal static void DimmedText(string text) => ColoredText(Theme.ColWhiteDim, text);

    internal static void DimmedTextWrapped(string text)
    {
        ImGui.PushStyleColor(ImGuiCol.Text, Theme.ColWhiteDim);
        ImGui.TextWrapped(text);
        ImGui.PopStyleColor();
    }

    internal static void GoldText(string text)
    {
        ImGui.PushStyleColor(ImGuiCol.Text, Styles.Themed(Theme.ColGold, ImGuiCol.Text));
        ImGui.TextUnformatted(text);
        ImGui.PopStyleColor();
    }

    // Set once at startup
    internal static IFontHandle? TitleFont;

    // The heading of a popup or side panel
    internal static void Title(string text, Vector4? colour = null)
    {
        using (TitleFont?.Push())
            ColoredText(colour ?? Styles.Themed(Theme.ColGold, ImGuiCol.Text), text);
    }

    // For lists with nothing in them: fills the height the list would have had, so what's below never shifts
    internal static void EmptyState(string id, string text, float height)
    {
        ImGui.BeginChild(id, new Vector2(0, height));
        var spare = ImGui.GetContentRegionAvail() - ImGui.CalcTextSize(text);
        ImGui.SetCursorPos(Vector2.Max(Vector2.Zero, spare / 2f));
        DimmedText(text);
        ImGui.EndChild();
    }

    // Green and red stay coloured in both modes; with the custom theme off they follow Dalamud's style editor
    internal static void GreenText(string text) => ColoredText(Theme.ColGreen, text);

    internal static void RedText(string text) => ColoredText(Theme.ColRed, text);

    // SetTooltip treats its argument as a format string, so player text with % would garble or crash
    internal static void Tooltip(string text)
    {
        ImGui.BeginTooltip();
        ImGui.TextUnformatted(text);
        ImGui.EndTooltip();
    }

    internal static void TooltipOnHover(string text)
    {
        if (ImGui.IsItemHovered()) Tooltip(text);
    }

    // Puts the next item on the current line, pushed to the right edge so `text` ends flush with it
    internal static void SameLineRight(string text)
    {
        ImGui.SameLine();
        var offset = ImGui.GetContentRegionAvail().X - ImGui.CalcTextSize(text).X;
        if (offset > 0) ImGui.SetCursorPosX(ImGui.GetCursorPosX() + offset);
    }

    internal static void CenterCursorForWidth(float width) =>
        ImGui.SetCursorPosX(ImGui.GetCursorPosX() + (ImGui.GetContentRegionAvail().X - width) * 0.5f);
}
