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

    // The gold header row every themed table uses
    internal static void TableHeadersRow()
    {
        using (TableHeader())
            ImGui.TableHeadersRow();
    }

    // ── Scopes: `using (Styles.GoldButton()) { ... }` pops exactly what it pushed ──

    internal static UiScope WindowTheme() => new(
        ImRaii.PushColor(ImGuiCol.WindowBg, FadeT(Theme.ColSecondary, ImGuiCol.WindowBg))
            .Push(ImGuiCol.Text, T(Theme.ColWhite, ImGuiCol.Text))
            .Push(ImGuiCol.TitleBg, T(Theme.ColHighlight, ImGuiCol.TitleBg))
            .Push(ImGuiCol.TitleBgActive, T(Theme.ColHighlight, ImGuiCol.TitleBgActive))
            .Push(ImGuiCol.FrameBg, T(Theme.ColPrimary, ImGuiCol.FrameBg))
            .Push(ImGuiCol.FrameBgHovered, T(Theme.ColHighlight, ImGuiCol.FrameBgHovered))
            .Push(ImGuiCol.ScrollbarBg, FadeT(Theme.ColHighlight, ImGuiCol.ScrollbarBg))
            .Push(ImGuiCol.ScrollbarGrab, T(Theme.ColGoldSub, ImGuiCol.ScrollbarGrab))
            .Push(ImGuiCol.ScrollbarGrabHovered, T(Theme.ColGoldMid, ImGuiCol.ScrollbarGrabHovered))
            .Push(ImGuiCol.ScrollbarGrabActive, T(Theme.ColGold, ImGuiCol.ScrollbarGrabActive))
            .Push(ImGuiCol.ResizeGrip, T(Theme.ColGoldSub, ImGuiCol.ResizeGrip))
            .Push(ImGuiCol.ResizeGripHovered, T(Theme.ColGoldMid, ImGuiCol.ResizeGripHovered))
            .Push(ImGuiCol.ResizeGripActive, T(Theme.ColGold, ImGuiCol.ResizeGripActive)));

    internal static UiScope PopupTheme() => new(
        ImRaii.PushColor(ImGuiCol.Text, T(Theme.ColWhite, ImGuiCol.Text))
            .Push(ImGuiCol.WindowBg, FadeT(Theme.ColSecondary, ImGuiCol.WindowBg))
            .Push(ImGuiCol.TitleBg, T(Theme.ColHighlight, ImGuiCol.TitleBg))
            .Push(ImGuiCol.TitleBgActive, T(Theme.ColHighlight, ImGuiCol.TitleBgActive)));

    internal static UiScope TablePopupTheme() => new(
        ImRaii.PushColor(ImGuiCol.Text, T(Theme.ColWhite, ImGuiCol.Text))
            .Push(ImGuiCol.WindowBg, FadeT(Theme.ColSecondary, ImGuiCol.WindowBg))
            .Push(ImGuiCol.TitleBg, T(Theme.ColHighlight, ImGuiCol.TitleBg))
            .Push(ImGuiCol.TitleBgActive, T(Theme.ColHighlight, ImGuiCol.TitleBgActive))
            .Push(ImGuiCol.TableBorderLight, T(Theme.ColGoldMid, ImGuiCol.TableBorderLight))
            .Push(ImGuiCol.TableBorderStrong, T(Theme.ColGold, ImGuiCol.TableBorderStrong)));

    internal static UiScope ChartWindowTheme() => new(
        ImRaii.PushColor(ImGuiCol.WindowBg, FadeT(Theme.ColSecondary, ImGuiCol.WindowBg))
            .Push(ImGuiCol.Text, T(Theme.ColWhite, ImGuiCol.Text))
            .Push(ImGuiCol.TitleBg, T(Theme.ColHighlight, ImGuiCol.TitleBg))
            .Push(ImGuiCol.TitleBgActive, T(Theme.ColHighlight, ImGuiCol.TitleBgActive))
            .Push(ImGuiCol.FrameBg, T(Theme.ColPrimary, ImGuiCol.FrameBg))
            .Push(ImGuiCol.ResizeGrip, T(Vector4.Zero, ImGuiCol.ResizeGrip))
            .Push(ImGuiCol.ResizeGripHovered, T(Theme.ColGoldMid, ImGuiCol.ResizeGripHovered))
            .Push(ImGuiCol.ResizeGripActive, T(Theme.ColGold, ImGuiCol.ResizeGripActive)));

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
        ImRaii.PushColor(ImGuiCol.TableHeaderBg, FadeT(Theme.ColPrimary, ImGuiCol.TableHeaderBg))
            .Push(ImGuiCol.Text, Theme.ColGold));

    internal static UiScope SearchInput() => new(
        ImRaii.PushColor(ImGuiCol.Border, T(Theme.ColGoldMid, ImGuiCol.Border)),
        ImRaii.PushStyle(ImGuiStyleVar.FrameBorderSize, 1f));

    internal static UiScope GoldCombo() => new(
        ImRaii.PushColor(ImGuiCol.Text, T(Theme.ColWhite, ImGuiCol.Text))
            .Push(ImGuiCol.Border, T(Theme.ColGoldMid, ImGuiCol.Border))
            .Push(ImGuiCol.PopupBg, FadeT(Theme.ColSecondary, ImGuiCol.PopupBg))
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
    // Chain more onto the same scope: Styles.PopupTheme().PushStyle(ImGuiStyleVar.FrameRounding, 4f)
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
