using System;
using System.Numerics;
using Dalamud.Bindings.ImGui;
using Dalamud.Interface.Utility.Raii;

namespace HoliestFluffiness;

// Themed ImGui colour and style-var scopes
internal static class Styles
{
    // With the custom theme off the ambient Dalamud colour is pushed, a visual no-op, so a scope
    // always has the same shape whatever the theme.

    private static Vector4 Amb(ImGuiCol slot) => ImGui.GetStyle().Colors[(int)slot];

    private static Vector4 T(Vector4 custom, ImGuiCol slot) => Theme.UseCustom ? custom : Amb(slot);

    // The custom colour when the custom theme is on, else whatever Dalamud's style has in that slot
    internal static Vector4 Themed(Vector4 custom, ImGuiCol slot) => T(custom, slot);

    // T plus the opacity knob, so backgrounds fade with the window body instead of sitting on top
    private static Vector4 FadeT(Vector4 custom, ImGuiCol slot) => Theme.Fade(Theme.UseCustom ? custom : Amb(slot));

    // The header row every themed table uses
    internal static void TableHeadersRow()
    {
        using (TableHeader())
            ImGui.TableHeadersRow();
    }

    // ── Scopes: `using (Styles.GoldButton()) { ... }` pops exactly what it pushed ──

    internal static UiScope WindowTheme() => new(
        ImRaii.PushColor(ImGuiCol.WindowBg, FadeT(Theme.ColSecondary, ImGuiCol.WindowBg))
            .Push(ImGuiCol.PopupBg, T(Theme.ColPrimary, ImGuiCol.PopupBg))
            .Push(ImGuiCol.Text, T(Theme.ColWhite, ImGuiCol.Text))
            .Push(ImGuiCol.TextDisabled, T(Theme.ColWhiteDim, ImGuiCol.TextDisabled))
            .Push(ImGuiCol.TitleBg, T(Theme.ColHighlight, ImGuiCol.TitleBg))
            .Push(ImGuiCol.TitleBgActive, T(Theme.ColHighlight, ImGuiCol.TitleBgActive))
            .Push(ImGuiCol.FrameBg, T(Theme.ColInput, ImGuiCol.FrameBg))
            .Push(ImGuiCol.FrameBgHovered, T(Theme.ColInputHov, ImGuiCol.FrameBgHovered))
            .Push(ImGuiCol.FrameBgActive, T(Theme.ColInputHov, ImGuiCol.FrameBgActive))
            .Push(ImGuiCol.Button, T(Theme.ColGrey, ImGuiCol.Button))
            .Push(ImGuiCol.ButtonHovered, T(Theme.ColGreyHov, ImGuiCol.ButtonHovered))
            .Push(ImGuiCol.ButtonActive, T(Theme.ColGreyAct, ImGuiCol.ButtonActive))
            .Push(ImGuiCol.Header, T(Theme.ColGoldSub, ImGuiCol.Header))
            .Push(ImGuiCol.HeaderHovered, T(Theme.ColGoldSub, ImGuiCol.HeaderHovered))
            .Push(ImGuiCol.HeaderActive, T(Theme.ColGoldMid, ImGuiCol.HeaderActive))
            .Push(ImGuiCol.CheckMark, T(Theme.ColGold, ImGuiCol.CheckMark))
            .Push(ImGuiCol.PlotHistogram, T(Theme.ColGold, ImGuiCol.PlotHistogram))
            .Push(ImGuiCol.Separator, T(Theme.ColLine, ImGuiCol.Separator))
            .Push(ImGuiCol.TableBorderLight, T(Theme.ColSecondary, ImGuiCol.TableBorderLight))
            .Push(ImGuiCol.TableBorderStrong, T(Theme.ColSecondary, ImGuiCol.TableBorderStrong))
            .Push(ImGuiCol.ScrollbarBg, FadeT(Theme.ColHighlight, ImGuiCol.ScrollbarBg))
            .Push(ImGuiCol.ScrollbarGrab, T(Theme.ColGoldSub, ImGuiCol.ScrollbarGrab))
            .Push(ImGuiCol.ScrollbarGrabHovered, T(Theme.ColGoldMid, ImGuiCol.ScrollbarGrabHovered))
            .Push(ImGuiCol.ScrollbarGrabActive, T(Theme.ColGold, ImGuiCol.ScrollbarGrabActive))
            .Push(ImGuiCol.ResizeGrip, T(Theme.ColGoldSub, ImGuiCol.ResizeGrip))
            .Push(ImGuiCol.ResizeGripHovered, T(Theme.ColGoldMid, ImGuiCol.ResizeGripHovered))
            .Push(ImGuiCol.ResizeGripActive, T(Theme.ColGold, ImGuiCol.ResizeGripActive)),
        ImRaii.PushStyle(ImGuiStyleVar.FrameRounding, UiConst.Rounding)
            .Push(ImGuiStyleVar.FramePadding, new Vector2(8f, ImGui.GetStyle().FramePadding.Y)));

    // The grip would sit on top of the graph or text that fills these
    internal static UiScope ChartWindowTheme() => WindowTheme()
        .Push(ImGuiCol.ResizeGrip, T(Vector4.Zero, ImGuiCol.ResizeGrip));

    // Solid gold for the one thing a window is there for, everything else stays soft
    internal static UiScope PrimaryButton() => !Theme.UseCustom ? GoldButton() : new(
        ImRaii.PushColor(ImGuiCol.Button, Theme.ColGold with { W = 0.9f })
            .Push(ImGuiCol.ButtonHovered, Theme.ColGold)
            .Push(ImGuiCol.ButtonActive, Theme.ColGold with { W = 0.7f })
            .Push(ImGuiCol.Text, Theme.ColHighlight));

    internal static UiScope GoldButton() => new(
        ImRaii.PushColor(ImGuiCol.Button, Theme.ColGoldSub)
            .Push(ImGuiCol.ButtonHovered, Theme.ColGoldMid)
            .Push(ImGuiCol.ButtonActive, Theme.ColGold)
            .Push(ImGuiCol.Text, Theme.ColGold));

    internal static UiScope GreenButton() => new(
        ImRaii.PushColor(ImGuiCol.Button, Theme.ColGreenSub)
            .Push(ImGuiCol.ButtonHovered, Theme.ColGreenMid)
            .Push(ImGuiCol.ButtonActive, Theme.ColGreen)
            .Push(ImGuiCol.Text, Theme.ColGreen));

    internal static UiScope BlueButton() => new(
        ImRaii.PushColor(ImGuiCol.Button, Theme.ColBlueSub)
            .Push(ImGuiCol.ButtonHovered, Theme.ColBlueMid)
            .Push(ImGuiCol.ButtonActive, Theme.ColBlue)
            .Push(ImGuiCol.Text, Theme.ColBlue));

    internal static UiScope GreyButton() => new(
        ImRaii.PushColor(ImGuiCol.Button, T(Theme.ColGrey, ImGuiCol.Button))
            .Push(ImGuiCol.ButtonHovered, T(Theme.ColGreyHov, ImGuiCol.ButtonHovered))
            .Push(ImGuiCol.ButtonActive, T(Theme.ColGreyAct, ImGuiCol.ButtonActive))
            .Push(ImGuiCol.Text, T(Theme.ColWhite, ImGuiCol.Text)));

    internal static UiScope GoldSlider() => new(
        ImRaii.PushColor(ImGuiCol.FrameBg, T(Theme.ColGoldSub, ImGuiCol.FrameBg))
            .Push(ImGuiCol.FrameBgHovered, T(Theme.ColGoldSub, ImGuiCol.FrameBgHovered))
            .Push(ImGuiCol.FrameBgActive, T(Theme.ColGoldSub, ImGuiCol.FrameBgActive))
            .Push(ImGuiCol.SliderGrab, T(Theme.ColGoldMid, ImGuiCol.SliderGrab))
            .Push(ImGuiCol.SliderGrabActive, T(Theme.ColGold, ImGuiCol.SliderGrabActive)));

    internal static UiScope TableHeader() => new(
        ImRaii.PushColor(ImGuiCol.TableHeaderBg, FadeT(Theme.ColTableHead, ImGuiCol.TableHeaderBg))
            .Push(ImGuiCol.Text, Theme.ColWhiteDim));

    internal static UiScope SearchInput() => new(
        ImRaii.PushColor(ImGuiCol.Border, T(Theme.ColInputBorder, ImGuiCol.Border)),
        ImRaii.PushStyle(ImGuiStyleVar.FrameBorderSize, 1f));

    internal static UiScope GoldCombo() => new(
        ImRaii.PushColor(ImGuiCol.Text, T(Theme.ColWhite, ImGuiCol.Text))
            .Push(ImGuiCol.Border, T(Theme.ColInputBorder, ImGuiCol.Border))
            .Push(ImGuiCol.PopupBg, T(Theme.ColPrimary, ImGuiCol.PopupBg))
            .Push(ImGuiCol.HeaderHovered, T(Theme.ColGoldMid, ImGuiCol.HeaderHovered))
            .Push(ImGuiCol.HeaderActive, T(Theme.ColGold, ImGuiCol.HeaderActive)),
        ImRaii.PushStyle(ImGuiStyleVar.FrameBorderSize, 1f));

    internal static UiScope GoldCheckbox() => new(
        ImRaii.PushColor(ImGuiCol.CheckMark, T(Theme.ColGold, ImGuiCol.CheckMark))
            .Push(ImGuiCol.Border, T(Theme.ColGold, ImGuiCol.Border)),
        ImRaii.PushStyle(ImGuiStyleVar.FrameBorderSize, 1f));
}

// Colours and style vars pushed together, popped together on Dispose. A struct, so a scope costs no
// allocation beyond ImRaii's own.
internal readonly struct UiScope(ImRaii.ColorDisposable? colors, ImRaii.StyleDisposable? styles = null) : IDisposable
{
    // Chain more onto the same scope: Styles.WindowTheme().PushStyle(ImGuiStyleVar.FrameRounding, 4f)
    public UiScope Push(ImGuiCol idx, Vector4 color, bool condition = true) =>
        new(colors?.Push(idx, color, condition) ?? ImRaii.PushColor(idx, color, condition), styles);

    public UiScope PushStyle(ImGuiStyleVar idx, float value) => new(colors, styles?.Push(idx, value) ?? ImRaii.PushStyle(idx, value));

    public UiScope PushStyle(ImGuiStyleVar idx, Vector2 value) => new(colors, styles?.Push(idx, value) ?? ImRaii.PushStyle(idx, value));

    public void Dispose()
    {
        styles?.Dispose();
        colors?.Dispose();
    }
}
