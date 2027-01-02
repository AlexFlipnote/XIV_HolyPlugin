using System;
using System.Globalization;
using System.Numerics;
using Dalamud.Bindings.ImGui;
using Dalamud.Interface;
using Dalamud.Game.Gui.FlyText;
using HoliestFluffiness.Handlers;

namespace HoliestFluffiness.Windows;

// Combat page: combat hit feedback and the PvP kill announcer
public partial class ConfigWindow
{
    private void DrawCombatHitSettings()
    {
        if (!BeginFeatureGroup("Combat hits",
                "Adds audio and visual feedback to combat events like critical hits and direct hits, built to be expanded over time. " +
                "The default sounds are heavily inspired by TF2, a game near and dear to my heart.",
                configuration.CombatDcEnabled || configuration.CombatDcShowText,
                configuration.CombatCEnabled || configuration.CombatCShowText,
                configuration.CombatDEnabled || configuration.CombatDShowText,
                configuration.CombatChoEnabled || configuration.CombatChoShowText,
                configuration.CombatChtEnabled || configuration.CombatChtShowText)) return;

        DrawCombatBlock(
            "dc", "Direct Critical Hit", FlyTextKind.DamageCritDh, SoundEngine.Bundled(SoundPaths.CombatDirectCritical),
            configuration.CombatDcEnabled,   v => { configuration.CombatDcEnabled  = v; configuration.Save(); },
            configuration.CombatDcShowText,  v => { configuration.CombatDcShowText = v; configuration.Save(); },
            configuration.CombatDcText,      v => configuration.CombatDcText      = v,
            configuration.CombatDcSound,     v => { configuration.CombatDcSound    = v; configuration.Save(); },
            configuration.CombatDcVol,       v => configuration.CombatDcVol       = v,
            firstSet: true);

        DrawCombatBlock(
            "c", "Critical Hit", FlyTextKind.DamageCrit, SoundEngine.Bundled(SoundPaths.CombatCritical),
            configuration.CombatCEnabled,   v => { configuration.CombatCEnabled  = v; configuration.Save(); },
            configuration.CombatCShowText,  v => { configuration.CombatCShowText = v; configuration.Save(); },
            configuration.CombatCText,      v => configuration.CombatCText       = v,
            configuration.CombatCSound,     v => { configuration.CombatCSound    = v; configuration.Save(); },
            configuration.CombatCVol,       v => configuration.CombatCVol        = v);

        DrawCombatBlock(
            "d", "Direct Hit", FlyTextKind.DamageDh, SoundEngine.Bundled(SoundPaths.CombatCritical),
            configuration.CombatDEnabled,   v => { configuration.CombatDEnabled  = v; configuration.Save(); },
            configuration.CombatDShowText,  v => { configuration.CombatDShowText = v; configuration.Save(); },
            configuration.CombatDText,      v => configuration.CombatDText       = v,
            configuration.CombatDSound,     v => { configuration.CombatDSound    = v; configuration.Save(); },
            configuration.CombatDVol,       v => configuration.CombatDVol        = v);

        DrawCombatBlock(
            "cho", "Critical Heal (own)", FlyTextKind.HealingCrit, SoundEngine.Bundled(SoundPaths.CombatCritical),
            configuration.CombatChoEnabled,   v => { configuration.CombatChoEnabled  = v; configuration.Save(); },
            configuration.CombatChoShowText,  v => { configuration.CombatChoShowText = v; configuration.Save(); },
            configuration.CombatChoText,      v => configuration.CombatChoText      = v,
            configuration.CombatChoSound,     v => { configuration.CombatChoSound    = v; configuration.Save(); },
            configuration.CombatChoVol,       v => configuration.CombatChoVol       = v);

        DrawCombatBlock(
            "cht", "Critical Heal (others + fairies)", FlyTextKind.HealingCrit, SoundEngine.Bundled(SoundPaths.CombatHeal),
            configuration.CombatChtEnabled,   v => { configuration.CombatChtEnabled  = v; configuration.Save(); },
            configuration.CombatChtShowText,  v => { configuration.CombatChtShowText = v; configuration.Save(); },
            configuration.CombatChtText,      v => configuration.CombatChtText      = v,
            configuration.CombatChtSound,     v => { configuration.CombatChtSound    = v; configuration.Save(); },
            configuration.CombatChtVol,       v => configuration.CombatChtVol       = v);
        EndFeature();
    }

    private void DrawPvpKillSettings()
    {
        if (!BeginFeature("PvP kill announcer##pvpkill", configuration.PvpKillEnabled, v => configuration.PvpKillEnabled = v,
                pvpKillHandler.IsAvailable
                    ? "League-style callouts for your kills in PvP, with a sound and big text. Only killing blows count, and streaks reset when you die."
                    : "Unavailable: the game function could not be hooked.",
                pvpKillHandler.IsAvailable)) return;

        ImGui.BeginDisabled(!configuration.PvpKillEnabled);
        ConfigSliderInt("Streak window (s)##pvpkillwindow", configuration.PvpKillWindowSeconds, 3, 60,
            v => configuration.PvpKillWindowSeconds = v,
            hint: "(default 10)", desc: "How long after a kill the next one still adds to the streak. After a quadra kill, a penta gets at least 30s, like in League.");

        NestedLabel("Sound");
        ImGui.Indent(NestedIndent);
        ConfigCheckbox(
            "Play sound##pvpkillsound",
            configuration.PvpKillSound,
            v => configuration.PvpKillSound = v);
        ConfigSliderFloat("Volume##pvpkillvol", configuration.PvpKillVolume * 100f, 0f, 100f,
            v => configuration.PvpKillVolume = v / 100f, format: "%.0f%%");
        ImGui.Unindent(NestedIndent);

        NestedLabel("Text");
        ImGui.Indent(NestedIndent);
        ConfigCheckbox(
            "Show text##pvpkilltext",
            configuration.PvpKillShowText,
            v => configuration.PvpKillShowText = v);
        ConfigSliderFloat("Text size##pvpkillscale", configuration.PvpKillTextScale, 0.5f, 2f,
            v => configuration.PvpKillTextScale = v, format: "%.2fx");

        ConfigSliderFloat("Text height##pvpkillheight", configuration.PvpKillTextHeight * 100f, 5f, 90f,
            v => configuration.PvpKillTextHeight = v / 100f, format: "%.0f%% from top");

        RowGap();
        using (ButtonStyle())
        {
            if (Widgets.Button(FontAwesomeIcon.Undo, "Reset text to default##pvpkilltextreset"))
            {
                configuration.PvpKillTextScale  = Configuration.DefaultPvpKillTextScale;
                configuration.PvpKillTextHeight = Configuration.DefaultPvpKillTextHeight;
                configuration.Save();
            }
        }
        ImGui.Unindent(NestedIndent);

        DrawPvpKillCallouts("Multikills", PvpKillHandler.Multikills);
        DrawPvpKillCallouts("Killing sprees", PvpKillHandler.Sprees);
        DrawPvpKillCallouts("Other", PvpKillHandler.Others);
        ImGui.EndDisabled();
        EndFeature();
    }

    // One group of callouts: a header, then each callout as a toggle with its trigger underneath,
    // and a full-size Test button to the right, centred on the two lines
    private void DrawPvpKillCallouts(string header, PvpKillHandler.Callout[] callouts)
    {
        NestedLabel(header);
        ImGui.Indent(NestedIndent);

        foreach (var c in callouts)
        {
            var (name, desc) = PvpKillCalloutInfo.TryGetValue(c.Id, out var info) ? info : (c.Text, "");
            ConfigCheckbox(
                $"{name}##pvpkillon{c.Id}",
                pvpKillHandler.IsOn(c),
                v => pvpKillHandler.SetOn(c, v),
                string.Format(CultureInfo.InvariantCulture, desc, configuration.PvpKillWindowSeconds));

            var rowMin = ImGui.GetItemRectMin();
            var rowMax = ImGui.GetItemRectMax();
            ImGui.SameLine();
            ImGui.SetCursorScreenPos(new Vector2(
                Math.Max(rowMin.X + PvpKillTestColumn, rowMax.X + 12f),
                rowMin.Y + (rowMax.Y - rowMin.Y - ImGui.GetFrameHeight()) * 0.5f));
            using (ButtonStyle())
            {
                if (Widgets.Button(FontAwesomeIcon.Play, $"Test##pvpkilltest{c.Id}")) pvpKillHandler.Test(c);
            }
        }
        ImGui.Unindent(NestedIndent);
    }

    private void DrawCombatBlock(
        string id, string label, FlyTextKind testKind, string defaultSound,
        bool enabled,  Action<bool>   setEnabled,
        bool showText, Action<bool>   setShowText,
        string text,   Action<string> setText,
        string sound,  Action<string> setSound,
        float vol,     Action<float>  setVol,
        bool firstSet = false)
    {
        ImGui.BeginGroup();

        if (firstSet) SectionRow();
        else RowGap(6);

        DimWrapped(label);

        ImGui.SameLine();
        using (ButtonStyle())
        {
            if (Widgets.Button(FontAwesomeIcon.Play, $"Test##{id}test"))
                combatHitHandler.TestHit(testKind, showText, text, enabled, sound, defaultSound, vol);
        }

        // Row 1: [x] Enable custom text  [textbox]
        using (CheckboxStyle())
        {
            var st = showText;
            SectionRow();
            if (ImGui.Checkbox($"Enable custom text##{id}st", ref st)) setShowText(st);
        }
        ImGui.SameLine(0, 8);
        ImGui.BeginDisabled(!showText);
        ImGui.SetNextItemWidth(220);
        var t = text;
        using (InputStyle())
        {
            if (ImGui.InputText($"##{id}txt", ref t, 64)) setText(t);
            if (ImGui.IsItemDeactivatedAfterEdit()) configuration.Save();
        }

        ImGui.EndDisabled();

        // Row 2: [x] Enable sound
        SectionRow();
        using (CheckboxStyle())
        {
            var en = enabled;
            if (ImGui.Checkbox($"Enable sound##{id}en", ref en)) setEnabled(en);
        }

        // Rows 3-4: sound settings (dimmed when disabled)
        ImGui.BeginDisabled(!enabled);

        ImGui.Dummy(new Vector2(0, 2));
        DrawSoundPicker(id, $"Combat hit: {label}", defaultSound, sound, vol, setSound, setVol, showTest: false);

        ImGui.EndDisabled();

        ImGui.EndGroup();
        Anchor(id, $"Combat hit: {label}", "Audio/visual feedback settings for this hit type");
    }
}
