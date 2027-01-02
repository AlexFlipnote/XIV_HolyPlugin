using System;
using Dalamud.Bindings.ImGui;
using HoliestFluffiness.Handlers;

namespace HoliestFluffiness.Windows;

public partial class ConfigWindow
{
    private void DrawPerformanceSection()
    {
        BeginSection("Performance", "Frame rate, rendering and ping.", filter: true);

        if (BeginFeature("Ping in server bar##serverinfoping", configuration.ServerInfoPingEnabled,
                v => configuration.ServerInfoPingEnabled = v, "Click the entry in-game to open the ping history chart."))
        {
            ImGui.BeginDisabled(!configuration.ServerInfoPingEnabled);
            ConfigCombo("Display##serverinfopingdisplay", (int)configuration.ServerInfoPingDisplay, PingDisplayModes,
                v => configuration.ServerInfoPingDisplay = (PingDisplay)v, width: 150, title: "Ping display mode");
            ImGui.EndDisabled();
            EndFeature();
        }

        if (BeginFeature("FPS in server bar##serverinfofps", configuration.ServerInfoFpsEnabled,
                v => configuration.ServerInfoFpsEnabled = v,
                "Left click opens the FPS chart, right click toggles the FPS limit. Turns green while a limit is holding."))
        {
            ConfigCheckbox(
                "Live FPS##serverinfofpslive",
                configuration.ServerInfoFpsLive,
                v => configuration.ServerInfoFpsLive = v,
                "Updates four times a second instead of once.");
            EndFeature();
        }

        if (BeginFeatureGroup("FPS limits", "For while you play, while alt-tabbed and while AFK.",
                configuration.FpsLimitEnabled, configuration.FpsLimitBackgroundEnabled, configuration.FpsLimitAfkEnabled))
        {
            ConfigCheckbox(
                "Limit FPS##fpslimit",
                configuration.FpsLimitEnabled,
                v => configuration.FpsLimitEnabled = v,
                "Any cap, not just 30 or 60. Set the game's own limit to none.");

            ImGui.BeginDisabled(!configuration.FpsLimitEnabled);
            ConfigSliderInt("Target FPS##fpslimittarget", configuration.FpsLimitTarget, FpsLimiterHandler.MinFps, FpsLimiterHandler.MaxFps,
                v => configuration.FpsLimitTarget = Math.Clamp(v, FpsLimiterHandler.MinFps, FpsLimiterHandler.MaxFps),
                hint: "(default 60)");
            ImGui.EndDisabled();

            ConfigCheckbox(
                "Limit FPS when unfocused##fpslimitbg",
                configuration.FpsLimitBackgroundEnabled,
                v => configuration.FpsLimitBackgroundEnabled = v,
                "While alt-tabbed. Turn off the game's own background limit.");

            ImGui.BeginDisabled(!configuration.FpsLimitBackgroundEnabled);
            ConfigSliderInt("Unfocused FPS##fpslimitbgtarget", configuration.FpsLimitBackgroundTarget, FpsLimiterHandler.MinBackgroundFps, FpsLimiterHandler.MaxBackgroundFps,
                v => configuration.FpsLimitBackgroundTarget = Math.Clamp(v, FpsLimiterHandler.MinBackgroundFps, FpsLimiterHandler.MaxBackgroundFps),
                hint: "(default 15)");
            ImGui.EndDisabled();

            ConfigCheckbox(
                "Limit FPS when AFK##fpslimitafk",
                configuration.FpsLimitAfkEnabled,
                v => configuration.FpsLimitAfkEnabled = v,
                "While /afk. Turn off the game's own AFK limit.");

            ImGui.BeginDisabled(!configuration.FpsLimitAfkEnabled);
            ConfigSliderInt("AFK FPS##fpslimitafktarget", configuration.FpsLimitAfkTarget, FpsLimiterHandler.MinBackgroundFps, FpsLimiterHandler.MaxBackgroundFps,
                v => configuration.FpsLimitAfkTarget = Math.Clamp(v, FpsLimiterHandler.MinBackgroundFps, FpsLimiterHandler.MaxBackgroundFps),
                hint: "(default 15)");
            ImGui.EndDisabled();
            EndFeature();
        }

        if (BeginFeature("High FPS physics fix##physicsenable", physicsHandler.IsEnabled,
                v => { configuration.PhysicsEnabled = v; physicsHandler.SetEnabled(v); },
                "Limits physics updates to a target FPS so hair/cloth physics behave correctly at high frame rates."))
        {
            ConfigSliderInt("Physics FPS##physicsfps", (int)configuration.PhysicsTargetFps, 1, 120,
                v => { configuration.PhysicsTargetFps = Math.Clamp(v, 1, 240); physicsHandler.Recalculate(); },
                hint: "(default 60)");
            EndFeature();
        }

        if (BeginFeature("Disable 3D rendering##disablerender", configuration.DisableRenderEnabled,
                v => configuration.DisableRenderEnabled = v,
                "Stops drawing the 3D world to lower GPU load while keeping the UI. Pairs well with an FPS limit."))
        {
            ConfigCombo("When##disablerendermode", (int)configuration.DisableRenderMode, DisableRenderModes,
                v => configuration.DisableRenderMode = (DisableRenderMode)v, width: 150, title: "Disable 3D rendering mode");

            ConfigCheckbox(
                "Force render state##disablerenderforce",
                configuration.DisableRenderForce,
                v => configuration.DisableRenderForce = v,
                "Reapplies the render state every frame so other plugins cannot change it.");
            EndFeature();
        }

        Feature("Skip fade##skipfade", configuration.SkipFadeEnabled,
            v =>
            {
                configuration.SkipFadeEnabled = v;
                renderingHandler.SetSkipFade(v);
            },
            renderingHandler.IsSkipFadeAvailable
                ? "Skips the black fade transitions, such as when changing zones. Plugins that wait on the fade may behave oddly."
                : "Unavailable: the memory signature for this tweak could not be found on your current game version.",
            renderingHandler.IsSkipFadeAvailable);

        EndSection(10);
    }

    private static readonly string[] PingDisplayModes = ["Last ping", "Average ping", "Both"];

    private static readonly string[] DisableRenderModes = ["When unfocused", "Always"];
}
