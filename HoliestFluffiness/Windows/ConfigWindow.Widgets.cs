using System;
using System.IO;
using System.Numerics;
using Dalamud.Bindings.ImGui;
using Dalamud.Interface;
using Dalamud.Interface.Utility.Raii;

namespace HoliestFluffiness.Windows;

public partial class ConfigWindow
{
    // ── Style helpers ─────────────────────────────────────────────────────────

    // Settings styles. With the custom theme off they push no colours at all (unlike Styles), so the
    // settings window follows Dalamud's style editor exactly; only the shape tweaks stay.
    private static UiScope GlobalStyle()
    {
        var custom = Theme.UseCustom;
        return new UiScope(
            ImRaii.PushColor(ImGuiCol.Text,              Theme.ColWhite,     custom)
                // The children cover the window and paint their own faded ChildBg, so a faded WindowBg
                // here would stack a second translucent layer and read as more opaque than asked for.
                // Default theme: the content children are transparent, so this is the only layer to fade.
                .Push(ImGuiCol.WindowBg,          custom ? Vector4.Zero : Theme.Fade(ImGui.GetStyle().Colors[(int)ImGuiCol.WindowBg]))
                .Push(ImGuiCol.FrameBg,           Theme.ColInput,     custom)
                .Push(ImGuiCol.FrameBgHovered,    Theme.ColInputHov,  custom)
                .Push(ImGuiCol.FrameBgActive,     Theme.ColInputHov,  custom)
                .Push(ImGuiCol.PopupBg,           Theme.ColPrimary,   custom)
                .Push(ImGuiCol.Header,            Theme.ColGoldSub,   custom)
                .Push(ImGuiCol.HeaderHovered,     Theme.ColGoldSub,   custom)
                .Push(ImGuiCol.HeaderActive,      Theme.ColGoldMid,   custom)
                .Push(ImGuiCol.Separator,         Theme.ColLine,      custom)
                .Push(ImGuiCol.TableBorderLight,  Theme.ColRowGap,    custom)
                .Push(ImGuiCol.TableBorderStrong, Theme.ColRowGap,    custom)
                .Push(ImGuiCol.ResizeGrip,        Theme.ColGoldSub,   custom)
                .Push(ImGuiCol.ResizeGripHovered, Theme.ColGoldMid,   custom)
                .Push(ImGuiCol.ResizeGripActive,  Theme.ColGold,      custom)
                .Push(ImGuiCol.TitleBg,           Theme.ColHighlight, custom)
                .Push(ImGuiCol.TitleBgActive,     Theme.ColHighlight, custom)
                .Push(ImGuiCol.SliderGrab,        Theme.ColGoldSub,   custom)
                .Push(ImGuiCol.SliderGrabActive,  Theme.ColGoldMid,   custom),
            ImRaii.PushStyle(ImGuiStyleVar.FrameRounding, UiConst.Rounding)
                .Push(ImGuiStyleVar.ItemSpacing, new Vector2(8, 6)));
    }

    private static UiScope ButtonStyle()
    {
        var custom = Theme.UseCustom;
        return new UiScope(
            ImRaii.PushColor(ImGuiCol.Button,        Theme.ColGoldSub, custom)
                .Push(ImGuiCol.ButtonHovered, Theme.ColGoldMid, custom)
                .Push(ImGuiCol.ButtonActive,  Theme.ColGold,    custom)
                .Push(ImGuiCol.Text,          Theme.ColGold,    custom),
            ImRaii.PushStyle(ImGuiStyleVar.FrameRounding, UiConst.Rounding));
    }

    private static UiScope CheckboxStyle()
    {
        var custom = Theme.UseCustom;
        return new UiScope(
            ImRaii.PushColor(ImGuiCol.CheckMark, Theme.ColGold, custom)
                .Push(ImGuiCol.Border, Theme.ColGold, custom),
            ImRaii.PushStyle(ImGuiStyleVar.FrameBorderSize, 1f));
    }

    private static UiScope InputStyle()
    {
        var custom = Theme.UseCustom;
        return new UiScope(
            ImRaii.PushColor(ImGuiCol.Border,        Theme.ColInputBorder, custom)
                .Push(ImGuiCol.Button,        Theme.ColGrey,    custom)
                .Push(ImGuiCol.ButtonHovered, Theme.ColGreyHov, custom)
                .Push(ImGuiCol.ButtonActive,  Theme.ColGreyAct, custom),
            ImRaii.PushStyle(ImGuiStyleVar.FrameBorderSize, 1f));
    }

    // One sound on one line: its name or checkbox, then the file and volume. Stacked ones line up.
    private void ConfigSound(string label, string title, string desc, bool on, Action<bool>? setOn,
        string defaultPath, string path, Action<string> setPath, float volume, Action<float> setVolume)
    {
        const float controlsX = 140f;
        var id = ExtractKey(label) ?? label;

        SectionRow();
        ImGui.BeginGroup();
        var left = ImGui.GetCursorPosX();
        if (setOn != null)
        {
            EventToggle(label, on, setOn);
        }
        else
        {
            ImGui.AlignTextToFramePadding();
            ImGui.TextUnformatted(ExtractTitle(label) ?? "");
        }
        Ui.TooltipOnHover(desc);

        ImGui.SameLine();
        ImGui.SetCursorPosX(left + controlsX);
        using (ImRaii.Disabled(!on))
            DrawSoundRow(id, defaultPath, path, volume, p => { setPath(p); configuration.Save(); }, setVolume, showTest: true);
        ImGui.EndGroup();
        Anchor(id, title, desc);
    }

    // File, volume, test and reset on one line. The file is a button, click it to pick another.
    private void DrawSoundRow(string id, string defaultPath, string configPath, float volume, Action<string> setPath, Action<float> setVolume, bool showTest)
    {
        var isDefault = string.IsNullOrEmpty(configPath);
        var spacing   = ImGui.GetStyle().ItemSpacing.X;
        var total     = SoundRowWidth(showTest ? 2 : 1);
        var fileW     = MathF.Floor((total - spacing) * 0.62f);

        var name = !isDefault ? Path.GetFileName(configPath) : string.IsNullOrEmpty(defaultPath) ? "No sound set" : "Default sound";
        using (InputStyle().Push(ImGuiCol.Button, Theme.ColInput, Theme.UseCustom).Push(ImGuiCol.ButtonHovered, Theme.ColInputHov, Theme.UseCustom)
                   .PushStyle(ImGuiStyleVar.ButtonTextAlign, new Vector2(0f, 0.5f)))
        {
            if (ImGui.Button($"{Widgets.Ellipsize(name, fileW - 36f)}##{id}browse", new Vector2(fileW, 0)))
                fileDialogManager.OpenFileDialog(
                    "Select sound file",
                    SoundEngine.FileFilter,
                    (ok, p) => { if (ok) setPath(p); });
        }
        Widgets.Icon(ImGui.GetWindowDrawList(), FontAwesomeIcon.FolderOpen,
            new Vector2(ImGui.GetItemRectMax().X - 15f, (ImGui.GetItemRectMin().Y + ImGui.GetItemRectMax().Y) / 2f), Theme.ColWhiteDim, 0.75f);
        Ui.TooltipOnHover(isDefault ? "Click to pick your own sound" : $"{configPath}\nClick to pick another one");

        ImGui.SameLine();
        ImGui.SetNextItemWidth(total - spacing - fileW);
        var vol = volume * 100f;
        using (InputStyle())
        {
            // Slider drags 0-100% (100% = normal full volume). No AlwaysClamp, so Ctrl+Click entry can
            // exceed the bar up to 300% to boost quiet files; the setter caps it there.
            if (ImGui.SliderFloat($"##{id}vol", ref vol, 0f, 100f, "%.0f%%"))
                setVolume(Math.Clamp(vol, 0f, 300f) / 100f);
            if (ImGui.IsItemDeactivatedAfterEdit()) configuration.Save();
        }
        Ui.TooltipOnHover("Volume. Ctrl+click to type it, up to 300% for quiet files.");

        if (showTest)
        {
            ImGui.SameLine();
            using (ButtonStyle())
            {
                if (Widgets.IconButton($"##{id}test", FontAwesomeIcon.Play, new Vector2(SmallButtonWidth, ImGui.GetFrameHeight())))
                    HoliestFluffiness.SoundEngine.Play(isDefault ? defaultPath : configPath, volume);
            }
            Ui.TooltipOnHover("Play it");
        }
        if (ResetButton($"{id}reset", "Back to the default sound", isDefault)) setPath("");
    }

    private const float SmallButtonWidth = 28f;

    // What's left of the line after that many small buttons, capped so it doesn't stretch across a wide window
    private static float SoundRowWidth(int buttons)
    {
        var right = featureRight > 0f ? featureRight : ImGui.GetCursorScreenPos().X + ImGui.GetContentRegionAvail().X - 10f;
        return Math.Clamp(right - ImGui.GetCursorScreenPos().X - buttons * (SmallButtonWidth + ImGui.GetStyle().ItemSpacing.X), 120f, 360f);
    }

    // On the same line as what it resets, greyed out when there's nothing to undo
    private static bool ResetButton(string id, string tooltip, bool isDefault)
    {
        bool clicked;
        ImGui.SameLine();
        using (Styles.GreyButton())
        using (ImRaii.Disabled(isDefault))
            clicked = Widgets.IconButton($"##{id}", FontAwesomeIcon.Undo, new Vector2(SmallButtonWidth, ImGui.GetFrameHeight()));
        Ui.TooltipOnHover(tooltip);
        return clicked;
    }

    // One thing that can happen in game: its name with a Test button right after it, then a line for the text and one for the sound
    private void DrawEventBlock(
        string id, string label, string searchTitle, string searchDesc, Action onTest,
        string textLabel, string textTooltip, int textLength, string defaultText,
        bool showText,     Action<bool>   setShowText,
        string text,       Action<string> setText,
        bool sound,        Action<bool>   setSound,
        string defaultSoundPath,
        string soundPath,  Action<string> setSoundPath,
        float volume,      Action<float>  setVolume,
        bool firstSet)
    {
        const float controlsX = 84f; // past the longest checkbox, so both lines start at the same spot

        if (!firstSet)
        {
            ImGui.Dummy(new Vector2(0, 4));
            RowLine();
        }

        SectionRow();
        ImGui.BeginGroup();
        var left = ImGui.GetCursorPosX();

        ImGui.AlignTextToFramePadding();
        ImGui.TextUnformatted(label);
        ImGui.SameLine();
        using (ButtonStyle())
        {
            if (Widgets.Button(FontAwesomeIcon.Play, $"Test##{id}test")) onTest();
        }

        EventToggle($"{textLabel}##{id}st", showText, setShowText);
        ImGui.SameLine();
        ImGui.SetCursorPosX(left + controlsX);
        using (ImRaii.Disabled(!showText))
        {
            ImGui.SetNextItemWidth(SoundRowWidth(1));
            var t = text;
            using (InputStyle())
            {
                if (ImGui.InputText($"##{id}txt", ref t, textLength)) setText(t);
                if (ImGui.IsItemDeactivatedAfterEdit()) configuration.Save();
            }
            Ui.TooltipOnHover(textTooltip);
            if (ResetButton($"{id}txtrst", "Back to the default text", text == defaultText))
            {
                setText(defaultText);
                configuration.Save();
            }
        }

        EventToggle($"Sound##{id}en", sound, setSound);
        ImGui.SameLine();
        ImGui.SetCursorPosX(left + controlsX);
        using (ImRaii.Disabled(!sound))
            DrawSoundRow(id, defaultSoundPath, soundPath, volume, setSoundPath, setVolume, showTest: false);

        ImGui.EndGroup();
        Anchor(id, searchTitle, searchDesc);
    }

    private void EventToggle(string label, bool on, Action<bool> set)
    {
        using var style = CheckboxStyle();
        if (!ImGui.Checkbox(label, ref on)) return;
        set(on);
        configuration.Save();
    }

    // `trailing` draws extra controls on the same line, right after the checkbox title
    private void ConfigCheckbox(string label, bool current, Action<bool> setter, string? desc = null, Action? trailing = null)
    {
        SectionRow();
        ImGui.BeginGroup();

        if (desc == null)
        {
            using (CheckboxStyle())
            {
                if (ImGui.Checkbox(label, ref current))
                {
                    setter(current);
                    configuration.Save();
                }
            }
            if (trailing != null) { ImGui.SameLine(); trailing(); }
        }
        else
        {
            // Display text is split from the ImGui id so the two can be positioned independently
            var sep  = label.IndexOf("##", StringComparison.Ordinal);
            var text = sep >= 0 ? label[..sep] : label;
            var id   = sep >= 0 ? label[sep..] : "##" + label;

            using (CheckboxStyle())
            {
                if (ImGui.Checkbox(id, ref current))
                {
                    setter(current);
                    configuration.Save();
                }
            }

            var boxMin = ImGui.GetItemRectMin();
            var boxMax = ImGui.GetItemRectMax();
            var textX  = boxMax.X + ImGui.GetStyle().ItemInnerSpacing.X + 2f;

            ImGui.SetCursorScreenPos(new Vector2(textX, boxMin.Y - 5f));
            ImGui.TextUnformatted(text);
            if (trailing != null)
            {
                // Zero vertical padding keeps the control on the title's line height, clear of the description
                ImGui.SameLine();
                using (ImRaii.PushStyle(ImGuiStyleVar.FramePadding, new Vector2(ImGui.GetStyle().FramePadding.X, 0f)))
                {
                    trailing();
                }
            }

            ImGui.SetCursorScreenPos(new Vector2(textX, boxMin.Y + 10f));
            DimWrapped(desc);
        }

        ImGui.EndGroup();
        Anchor(ExtractKey(label), ExtractTitle(label), desc);
    }

    // ── Config* helpers (combo/color/text/int) ───────────────────────────────
    // Same convention as above: label is "Display text##anchorkey", auto-registered via Anchor()

    private void ConfigCombo(string label, int currentIndex, string[] items, Action<int> setter,
        float width = 180, string? hint = null, bool padding = true, string? desc = null, string? title = null)
    {
        if (padding) SectionRow();
        ImGui.BeginGroup();
        Widgets.Dropdown($"##{ExtractKey(label) ?? label}", currentIndex >= 0 && currentIndex < items.Length ? items[currentIndex] : "", width, () =>
        {
            for (var i = 0; i < items.Length; i++)
            {
                if (!ImGui.Selectable($"{items[i]}##{i}", i == currentIndex)) continue;
                setter(i);
                configuration.Save();
            }
        });
        if (ExtractTitle(label) is { Length: > 0 } text)
        {
            ImGui.SameLine(0, ImGui.GetStyle().ItemInnerSpacing.X);
            ImGui.TextUnformatted(text);
        }
        if (hint != null) { ImGui.SameLine(); Ui.DimmedText(hint); }
        ImGui.EndGroup();
        Anchor(ExtractKey(label), title ?? ExtractTitle(label), desc);
    }

    private void ConfigColorEdit4(string label, Vector4 current, Action<Vector4> setter,
        ImGuiColorEditFlags flags = ImGuiColorEditFlags.NoInputs | ImGuiColorEditFlags.AlphaBar, string? desc = null, string? title = null)
    {
        ImGui.BeginGroup();
        if (ImGui.ColorEdit4(label, ref current, flags))
        {
            setter(current);
        }
        if (ImGui.IsItemDeactivatedAfterEdit()) configuration.Save();
        ImGui.EndGroup();
        Anchor(ExtractKey(label), title ?? ExtractTitle(label), desc);
    }

    // One row of [colour] Name [size slider], with the sliders lined up when several are stacked
    private void ConfigColorSize(string label, Vector4 colour, Action<Vector4> setColour,
        int size, int min, int max, Action<int> setSize, bool sizeEnabled = true, float width = 200, string? desc = null, string? title = null)
    {
        SectionRow();
        ImGui.BeginGroup();
        if (ImGui.ColorEdit4(label, ref colour, ImGuiColorEditFlags.NoInputs | ImGuiColorEditFlags.AlphaBar))
            setColour(colour);
        if (ImGui.IsItemDeactivatedAfterEdit()) configuration.Save();

        ImGui.SameLine(ImGui.GetFrameHeight() + ImGui.GetFontSize() * 8f);
        ImGui.SetNextItemWidth(width);
        using (ImRaii.Disabled(!sizeEnabled))
        using (InputStyle())
        {
            if (ImGui.SliderInt($"##{ExtractKey(label) ?? label}size", ref size, min, max, "Size: %d", ImGuiSliderFlags.AlwaysClamp))
                setSize(size);
            if (ImGui.IsItemDeactivatedAfterEdit()) configuration.Save();
        }
        ImGui.EndGroup();
        Anchor(ExtractKey(label), title ?? ExtractTitle(label), desc);
    }

    private void ConfigInputText(string label, string current, Action<string> setter,
        int maxLength = 128, float width = 220, string? hint = null, Action? onChange = null, string? desc = null)
    {
        SectionRow();
        ImGui.BeginGroup();
        ImGui.SetNextItemWidth(width);
        using (InputStyle())
        {
            if (ImGui.InputText(label, ref current, maxLength))
            {
                setter(current);
                onChange?.Invoke();
            }
            if (ImGui.IsItemDeactivatedAfterEdit()) configuration.Save();
        }
        if (hint != null) { ImGui.SameLine(); Ui.DimmedText(hint); }
        ImGui.EndGroup();
        Anchor(ExtractKey(label), ExtractTitle(label), desc);
    }

    private void ConfigInputInt(string label, int current, int min, int max, Action<int> setter,
        int step = 1, int stepFast = 10, float width = 90, string? hint = null, bool padding = true, string? desc = null)
    {
        if (padding) SectionRow();
        ImGui.BeginGroup();
        ImGui.SetNextItemWidth(width);
        using (InputStyle())
        {
            if (ImGui.InputInt(label, ref current, step, stepFast))
            {
                setter(Math.Clamp(current, min, max));
                configuration.Save();
            }
        }
        if (hint != null) { ImGui.SameLine(); Ui.DimmedText(hint); }
        ImGui.EndGroup();
        Anchor(ExtractKey(label), ExtractTitle(label), desc);
    }
}
