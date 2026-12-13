using System.Numerics;
using Dalamud.Bindings.ImGui;

namespace HoliestFluffiness;

// Themed ImGui colour/var push and pop pairs. Each pair moves a fixed count.
internal static class Styles
{
    // ── ImGui style helpers ───────────────────────────────────────────────────
    // Each Push*/Pop* pair always moves a fixed colour count, so callers can PopStyleColor(N) safely.
    // With the custom theme off the ambient Dalamud colour is pushed, a visual no-op.

    private static Vector4 Amb(ImGuiCol slot) => ImGui.GetStyle().Colors[(int)slot];

    private static Vector4 T(Vector4 custom, ImGuiCol slot) => Theme.UseCustom ? custom : Amb(slot);

    // The custom colour when the custom theme is on, else whatever Dalamud's style has in that slot
    internal static Vector4 Themed(Vector4 custom, ImGuiCol slot) => T(custom, slot);

    // T plus the opacity knob, so backgrounds fade with the window body instead of sitting on top
    private static Vector4 FadeT(Vector4 custom, ImGuiCol slot) => Theme.Fade(Theme.UseCustom ? custom : Amb(slot));

    internal static void PushWindowTheme()
    {
        ImGui.PushStyleColor(ImGuiCol.WindowBg,             FadeT(Theme.ColSecondary, ImGuiCol.WindowBg));
        ImGui.PushStyleColor(ImGuiCol.Text,                 T(Theme.ColWhite,     ImGuiCol.Text));
        ImGui.PushStyleColor(ImGuiCol.TitleBg,              T(Theme.ColHighlight, ImGuiCol.TitleBg));
        ImGui.PushStyleColor(ImGuiCol.TitleBgActive,        T(Theme.ColHighlight, ImGuiCol.TitleBgActive));
        ImGui.PushStyleColor(ImGuiCol.FrameBg,              T(Theme.ColPrimary,   ImGuiCol.FrameBg));
        ImGui.PushStyleColor(ImGuiCol.FrameBgHovered,       T(Theme.ColHighlight, ImGuiCol.FrameBgHovered));
        ImGui.PushStyleColor(ImGuiCol.ScrollbarBg,          FadeT(Theme.ColHighlight, ImGuiCol.ScrollbarBg));
        ImGui.PushStyleColor(ImGuiCol.ScrollbarGrab,        T(Theme.ColGoldSub,   ImGuiCol.ScrollbarGrab));
        ImGui.PushStyleColor(ImGuiCol.ScrollbarGrabHovered, T(Theme.ColGoldMid,   ImGuiCol.ScrollbarGrabHovered));
        ImGui.PushStyleColor(ImGuiCol.ScrollbarGrabActive,  T(Theme.ColGold,      ImGuiCol.ScrollbarGrabActive));
        ImGui.PushStyleColor(ImGuiCol.ResizeGrip,           T(Theme.ColGoldSub,   ImGuiCol.ResizeGrip));
        ImGui.PushStyleColor(ImGuiCol.ResizeGripHovered,    T(Theme.ColGoldMid,   ImGuiCol.ResizeGripHovered));
        ImGui.PushStyleColor(ImGuiCol.ResizeGripActive,     T(Theme.ColGold,      ImGuiCol.ResizeGripActive));
    }
    internal static void PopWindowTheme() => ImGui.PopStyleColor(13);

    internal static void PushPopupTheme()
    {
        ImGui.PushStyleColor(ImGuiCol.Text,          T(Theme.ColWhite,     ImGuiCol.Text));
        ImGui.PushStyleColor(ImGuiCol.WindowBg,      FadeT(Theme.ColSecondary, ImGuiCol.WindowBg));
        ImGui.PushStyleColor(ImGuiCol.TitleBg,       T(Theme.ColHighlight, ImGuiCol.TitleBg));
        ImGui.PushStyleColor(ImGuiCol.TitleBgActive, T(Theme.ColHighlight, ImGuiCol.TitleBgActive));
    }
    internal static void PopPopupTheme() => ImGui.PopStyleColor(4);

    internal static void PushTablePopupTheme()
    {
        PushPopupTheme();
        ImGui.PushStyleColor(ImGuiCol.TableBorderLight,  T(Theme.ColGoldMid, ImGuiCol.TableBorderLight));
        ImGui.PushStyleColor(ImGuiCol.TableBorderStrong, T(Theme.ColGold,    ImGuiCol.TableBorderStrong));
    }
    internal static void PopTablePopupTheme() => ImGui.PopStyleColor(6);

    // The idle resize grip is invisible on purpose so it does not sit on top of the plot
    internal static void PushChartWindowTheme()
    {
        ImGui.PushStyleColor(ImGuiCol.WindowBg,          FadeT(Theme.ColSecondary, ImGuiCol.WindowBg));
        ImGui.PushStyleColor(ImGuiCol.Text,              T(Theme.ColWhite,     ImGuiCol.Text));
        ImGui.PushStyleColor(ImGuiCol.TitleBg,           T(Theme.ColHighlight, ImGuiCol.TitleBg));
        ImGui.PushStyleColor(ImGuiCol.TitleBgActive,     T(Theme.ColHighlight, ImGuiCol.TitleBgActive));
        ImGui.PushStyleColor(ImGuiCol.FrameBg,           T(Theme.ColPrimary,   ImGuiCol.FrameBg));
        ImGui.PushStyleColor(ImGuiCol.ResizeGrip,        T(Vector4.Zero,       ImGuiCol.ResizeGrip));
        ImGui.PushStyleColor(ImGuiCol.ResizeGripHovered, T(Theme.ColGoldMid,   ImGuiCol.ResizeGripHovered));
        ImGui.PushStyleColor(ImGuiCol.ResizeGripActive,  T(Theme.ColGold,      ImGuiCol.ResizeGripActive));
    }
    internal static void PopChartWindowTheme() => ImGui.PopStyleColor(8);

    internal static void PushGoldButton()
    {
        ImGui.PushStyleColor(ImGuiCol.Button,        Theme.ColGoldSub);
        ImGui.PushStyleColor(ImGuiCol.ButtonHovered, Theme.ColGoldMid);
        ImGui.PushStyleColor(ImGuiCol.ButtonActive,  Theme.ColGold);
        ImGui.PushStyleColor(ImGuiCol.Text,          Theme.ColGold);
    }
    internal static void PopGoldButton() => ImGui.PopStyleColor(4);

    internal static void PushGreenButton()
    {
        ImGui.PushStyleColor(ImGuiCol.Button,        Theme.ColGreenSub);
        ImGui.PushStyleColor(ImGuiCol.ButtonHovered, Theme.ColGreenMid);
        ImGui.PushStyleColor(ImGuiCol.ButtonActive,  Theme.ColGreen);
        ImGui.PushStyleColor(ImGuiCol.Text,          Theme.ColGreen);
    }
    internal static void PopGreenButton() => ImGui.PopStyleColor(4);

    internal static void PushBlueButton()
    {
        ImGui.PushStyleColor(ImGuiCol.Button,        Theme.ColBlueSub);
        ImGui.PushStyleColor(ImGuiCol.ButtonHovered, Theme.ColBlueMid);
        ImGui.PushStyleColor(ImGuiCol.ButtonActive,  Theme.ColBlue);
        ImGui.PushStyleColor(ImGuiCol.Text,          Theme.ColBlue);
    }
    internal static void PopBlueButton() => ImGui.PopStyleColor(4);

    internal static void PushGreyButton()
    {
        ImGui.PushStyleColor(ImGuiCol.Button,        T(Theme.ColGrey,    ImGuiCol.Button));
        ImGui.PushStyleColor(ImGuiCol.ButtonHovered, T(Theme.ColGreyHov, ImGuiCol.ButtonHovered));
        ImGui.PushStyleColor(ImGuiCol.ButtonActive,  T(Theme.ColGreyAct, ImGuiCol.ButtonActive));
        ImGui.PushStyleColor(ImGuiCol.Text,          T(Theme.ColWhite,   ImGuiCol.Text));
    }
    internal static void PopGreyButton() => ImGui.PopStyleColor(4);

    // Gold track and grab, matching the gold progress bars
    internal static void PushGoldSlider()
    {
        ImGui.PushStyleColor(ImGuiCol.FrameBg,          T(Theme.ColGoldSub, ImGuiCol.FrameBg));
        ImGui.PushStyleColor(ImGuiCol.FrameBgHovered,   T(Theme.ColGoldSub, ImGuiCol.FrameBgHovered));
        ImGui.PushStyleColor(ImGuiCol.FrameBgActive,    T(Theme.ColGoldSub, ImGuiCol.FrameBgActive));
        ImGui.PushStyleColor(ImGuiCol.SliderGrab,       T(Theme.ColGoldMid, ImGuiCol.SliderGrab));
        ImGui.PushStyleColor(ImGuiCol.SliderGrabActive, T(Theme.ColGold,    ImGuiCol.SliderGrabActive));
    }
    internal static void PopGoldSlider() => ImGui.PopStyleColor(5);

    internal static void PushTableHeader()
    {
        ImGui.PushStyleColor(ImGuiCol.TableHeaderBg, FadeT(Theme.ColPrimary, ImGuiCol.TableHeaderBg));
        ImGui.PushStyleColor(ImGuiCol.Text,          Theme.ColGold);
    }
    internal static void PopTableHeader() => ImGui.PopStyleColor(2);

    // The gold header row every themed table uses
    internal static void TableHeadersRow()
    {
        PushTableHeader();
        ImGui.TableHeadersRow();
        PopTableHeader();
    }

    internal static void PushSearchInput()
    {
        ImGui.PushStyleColor(ImGuiCol.Border, T(Theme.ColGoldMid, ImGuiCol.Border));
        ImGui.PushStyleVar(ImGuiStyleVar.FrameBorderSize, 1f);
    }
    internal static void PopSearchInput()
    {
        ImGui.PopStyleVar();
        ImGui.PopStyleColor();
    }

    // Gold border and gold-highlighted rows but white text; an all-gold combo reads as overdone
    internal static void PushGoldCombo()
    {
        ImGui.PushStyleColor(ImGuiCol.Text,          T(Theme.ColWhite,   ImGuiCol.Text));
        ImGui.PushStyleColor(ImGuiCol.Border,        T(Theme.ColGoldMid, ImGuiCol.Border));
        ImGui.PushStyleColor(ImGuiCol.PopupBg,       FadeT(Theme.ColSecondary, ImGuiCol.PopupBg));
        ImGui.PushStyleColor(ImGuiCol.HeaderHovered, T(Theme.ColGoldMid, ImGuiCol.HeaderHovered));
        ImGui.PushStyleColor(ImGuiCol.HeaderActive,  T(Theme.ColGold,    ImGuiCol.HeaderActive));
        ImGui.PushStyleVar(ImGuiStyleVar.FrameBorderSize, 1f);
    }
    internal static void PopGoldCombo()
    {
        ImGui.PopStyleColor(5);
        ImGui.PopStyleVar();
    }

    internal static void PushGoldCheckbox()
    {
        ImGui.PushStyleColor(ImGuiCol.CheckMark, T(Theme.ColGold, ImGuiCol.CheckMark));
        ImGui.PushStyleColor(ImGuiCol.Border,    T(Theme.ColGold, ImGuiCol.Border));
        ImGui.PushStyleVar(ImGuiStyleVar.FrameBorderSize, 1f);
    }
    internal static void PopGoldCheckbox()
    {
        ImGui.PopStyleColor(2);
        ImGui.PopStyleVar();
    }
}
