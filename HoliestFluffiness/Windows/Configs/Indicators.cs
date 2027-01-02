using Dalamud.Bindings.ImGui;
using HoliestFluffiness.Handlers;

namespace HoliestFluffiness.Windows;

public partial class ConfigWindow
{
    private readonly HideMpBarsHandler hideMpBarsHandler;

    private readonly ActionFadeHandler actionFadeHandler;

    private readonly LocationDtrHandler locationDtrHandler;

    private void DrawIndicatorsSection()
    {
        BeginSection("HUD", "In-game indicators and changes to the game's own UI.", filter: true);

        Feature("Cast bar aetheryte names##castbaraetheryte", configuration.CastBarAetheryteEnabled,
            v => configuration.CastBarAetheryteEnabled = v,
            "Replaces the generic cast bar text with the actual aetheryte name when using Teleport.");

        Feature("Duty queue timer##dutytimer", configuration.DutyTimerEnabled, v => configuration.DutyTimerEnabled = v,
            "Shows estimated remaining queue time in the duty ready check dialog.");

        Feature("Hide hotbar lock##hotbarlock", configuration.HotbarLockHidden,
            v =>
            {
                configuration.HotbarLockHidden = v;
                if (!v) clientTweaksHandler?.RestoreHotbarLock();
            },
            "Hides the padlock icon on the action bar");

        if (BeginFeature("Location in server bar##locationdtr", configuration.LocationDtrEnabled,
                v => configuration.LocationDtrEnabled = v,
                "Hover the entry in-game for the full location, click it to copy."))
        {
            ImGui.BeginDisabled(!configuration.LocationDtrEnabled);
            ConfigInputText("Location text##locationdtrformat", configuration.LocationDtrFormat,
                v => configuration.LocationDtrFormat = v, width: 240,
                hint: "(empty = default)",
                desc: "What the server bar shows. Empty or repeated tags are left out, along with the separator in front of them.");

            ConfigInputText("Tooltip text##locationdtrtooltip", configuration.LocationDtrTooltipFormat,
                v => configuration.LocationDtrTooltipFormat = v, width: 240,
                hint: "(empty = default, \\n = new line)",
                desc: "What hovering the entry shows. Type \\n for a new line.");
            RowGap(0);

            var current        = locationDtrHandler.Current;
            var previewText    = LocationDtrHandler.Format(configuration.LocationDtrFormat, current, Configuration.DefaultLocationDtrFormat);
            var previewTooltip = LocationDtrHandler.Format(configuration.LocationDtrTooltipFormat, current, Configuration.DefaultLocationDtrTooltipFormat);
            var locationHelp   = $"Tags: {LocationInfo.Tags}\n{LocationInfo.ShortHint}";
            if (previewText.Length > 0)
                locationHelp += $"\nPreview: {previewText}\nTooltip: {previewTooltip.Replace("\n", " / ")}";
            Ui.DimmedText(locationHelp);
            ImGui.EndDisabled();
            EndFeature();
        }

        if (BeginFeature("Fade loot button##lootfade", configuration.LootFadeEnabled, v => configuration.LootFadeEnabled = v,
                "Fades the loot roll window once you've rolled on everything available."))
        {
            ImGui.BeginDisabled(!configuration.LootFadeEnabled);
            ConfigSliderFloat("Fade amount##lootfadeamount", configuration.LootFadePercent * 100f, 0f, 95f,
                v => configuration.LootFadePercent = v / 100f, width: 200, format: "%.0f%%",
                hint: "(0% = no fade)");
            ImGui.EndDisabled();
            EndFeature();
        }

        if (BeginFeature("Fade synced down actions##actionfade", configuration.ActionFadeEnabled,
                v => { configuration.ActionFadeEnabled = v; actionFadeHandler.SetEnabled(v); },
                actionFadeHandler.IsAvailable
                    ? "Fades hotbar actions above your current level, like when synced down in a duty. Cooldowns and resources are left alone."
                    : "Unavailable: the hotbar update could not be hooked on your current game version.",
                actionFadeHandler.IsAvailable))
        {
            ImGui.BeginDisabled(!actionFadeHandler.IsAvailable);
            ImGui.BeginDisabled(!configuration.ActionFadeEnabled);
            ConfigSliderFloat("Fade amount##actionfadeamount", configuration.ActionFadePercent * 100f, 0f, 90f,
                v => configuration.ActionFadePercent = v / 100f, width: 200, format: "%.0f%%",
                hint: "(default 70%)");
            ImGui.EndDisabled();
            ImGui.EndDisabled();
            EndFeature();
        }

        if (BeginFeatureGroup("Hide MP bars", "Hides the MP bar for jobs that don't use MP (melee, tanks, ranged physical, etc.).",
                configuration.HideMpBarsPartyList, configuration.HideMpBarsParamWidget))
        {
            ConfigCheckbox(
                "In party list##hidempparty",
                configuration.HideMpBarsPartyList,
                v => { configuration.HideMpBarsPartyList = v; if (!v) hideMpBarsHandler?.ResetPartyList(); },
                "The MP bar to right right of HP in party list.");

            ConfigCheckbox(
                "In parameter bar (own HP/MP)##hidempparam",
                configuration.HideMpBarsParamWidget,
                v => { configuration.HideMpBarsParamWidget = v; if (!v) hideMpBarsHandler?.ResetParamWidget(); },
                "The HP/MP block shown near your hotbars.");
            EndFeature();
        }

        EndSection(10);
    }
}
