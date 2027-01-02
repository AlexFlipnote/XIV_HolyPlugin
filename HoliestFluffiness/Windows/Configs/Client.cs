using System;
using Dalamud.Bindings.ImGui;
using HoliestFluffiness.Handlers;

namespace HoliestFluffiness.Windows;

public partial class ConfigWindow
{
    private readonly ClientTweaksHandler clientTweaksHandler;

    private readonly RenderingHandler renderingHandler;

    private readonly MediaHandler? mediaHandler;

    private void DrawClientSection()
    {
        BeginSection("Client", "Settings that change client/application behaviour.");

        ConfigCheckbox(
            "Show ping in server bar##serverinfoping",
            configuration.ServerInfoPingEnabled,
            v => configuration.ServerInfoPingEnabled = v,
            "Click the entry in-game to open the ping history chart.",
            trailing: () =>
            {
                ImGui.BeginDisabled(!configuration.ServerInfoPingEnabled);
                ConfigCombo("##serverinfopingdisplay", (int)configuration.ServerInfoPingDisplay, PingDisplayModes,
                    v => configuration.ServerInfoPingDisplay = (PingDisplay)v, width: 150, padding: false,
                    title: "Ping display mode");
                ImGui.EndDisabled();
            });

        ConfigCheckbox(
            "Always yes##alwaysyes",
            configuration.AlwaysYesEnabled,
            v => configuration.AlwaysYesEnabled = v,
            "Defaults confirmation dialogs to the yes button, so pressing confirm button, accepts right away.");

        ConfigCheckbox(
            "Alt + F4 exit game##altf4exit",
            configuration.AltF4ExitEnabled,
            v => configuration.AltF4ExitEnabled = v,
            "Pressing Alt + F4 closes the game safely through its normal shutdown.");

        ImGui.BeginDisabled(!fastMouseClickFixHandler.IsAvailable);
        ConfigCheckbox(
            "Fast mouse click fix##fastmouseclickfix",
            fastMouseClickFixHandler.IsEnabled,
            v => { configuration.FastMouseClickFixEnabled = v; fastMouseClickFixHandler.SetEnabled(v); },
            fastMouseClickFixHandler.IsAvailable
                ? "Removes an artificial delay the client imposes between mouse clicks."
                : "Unavailable: the memory signature for this fix could not be found on your current game version.");
        ImGui.EndDisabled();

        ConfigCheckbox(
            "Better draw/sheathe##drawsheatheemote",
            configuration.DrawSheatheEmoteEnabled,
            v => configuration.DrawSheatheEmoteEnabled = v,
            "Replaces your draw/sheathe weapon keybind with the /draw and /sheathe emotes when possible.");

        ConfigCheckbox(
            "Enable notes##notesenabled",
            configuration.NotesEnabled,
            v => configuration.NotesEnabled = v,
            "Turns on the /notes command and its window, for notes that can pop up on login or in a duty. " +
            "Turning it off keeps the notes you already have.");

        ConfigCheckbox(
            "Enable aliases##aliasesenabled",
            configuration.AliasesEnabled,
            v => configuration.AliasesEnabled = v,
            "Adds an Aliases tab where you make your own commands that run one or more others, like a macro.");

        SubsectionLabel(
            "Wotsit",
            "Find things from this plugin in the search of the Wotsit plugin.");

        ConfigCheckbox(
            "Add commands to Wotsit##wotsitcommands",
            configuration.WotsitCommandsEnabled,
            v => configuration.WotsitCommandsEnabled = v,
            "Commands for features you have turned on, plus your own aliases. Picking one runs it.");

        ConfigCheckbox(
            "Add settings to Wotsit##wotsitsettings",
            configuration.WotsitSettingsEnabled,
            v => configuration.WotsitSettingsEnabled = v,
            "Picking one opens this window at that setting, it doesn't change anything.");

        if ((configuration.WotsitCommandsEnabled || configuration.WotsitSettingsEnabled) && !wotsitHandler.IsConnected)
        {
            SectionRow();
            Ui.DimmedTextWrapped("Wotsit is not loaded right now. Everything is added by itself once it is.");
        }

        SubsectionLabel(
            "Window title",
            "When the game launches, change the window title to something else.");

        ConfigInputText("Title prefix##clientprefix", configuration.ClientTitlePrefix,
            v => configuration.ClientTitlePrefix = v, width: 240,
            hint: $"(empty = {GameConstants.DefaultWindowTitle})", onChange: onClientSettingsChanged);

        ConfigCheckbox(
            "Append name on login##clientappend",
            configuration.ClientAppendNameOnLogin,
            v =>
            {
                configuration.ClientAppendNameOnLogin = v;
                onClientSettingsChanged();
            },
            "Shows \"PREFIX / NAME @ WORLD\" while logged in");

        SubsectionLabel("Rendering");

        ImGui.BeginDisabled(!renderingHandler.IsSkipFadeAvailable);
        ConfigCheckbox(
            "Skip fade##skipfade",
            configuration.SkipFadeEnabled,
            v =>
            {
                configuration.SkipFadeEnabled = v;
                renderingHandler.SetSkipFade(v);
            },
            renderingHandler.IsSkipFadeAvailable
                ? "Skips the black fade transitions, such as when changing zones. Plugins that wait on the fade may behave oddly."
                : "Unavailable: the memory signature for this tweak could not be found on your current game version.");
        ImGui.EndDisabled();

        ConfigCheckbox(
            "Disable 3D rendering##disablerender",
            configuration.DisableRenderEnabled,
            v => configuration.DisableRenderEnabled = v,
            "Stops drawing the 3D world to lower GPU load while keeping the UI. Pairs well with an FPS limit.",
            trailing: () =>
            {
                ImGui.BeginDisabled(!configuration.DisableRenderEnabled);
                ConfigCombo("##disablerendermode", (int)configuration.DisableRenderMode, DisableRenderModes,
                    v => configuration.DisableRenderMode = (DisableRenderMode)v, width: 140, padding: false,
                    title: "Disable 3D rendering mode");
                ImGui.EndDisabled();
            });

        ImGui.BeginDisabled(!configuration.DisableRenderEnabled);
        ConfigCheckbox(
            "Force render state##disablerenderforce",
            configuration.DisableRenderForce,
            v => configuration.DisableRenderForce = v,
            "Reapplies the render state every frame so other plugins cannot change it.");
        ImGui.EndDisabled();

        SubsectionLabel("Flash taskbar on...",
            "Flashes the FFXIV taskbar icon when you are alt-tabbed. Useful if you have " +
            "game sounds disabled while in the background and don't want to miss events.");

        ConfigCheckbox(
            "Incoming tell##clientflashtell",
            configuration.ClientFlashOnTell,
            v => configuration.ClientFlashOnTell = v);

        ConfigCheckbox(
            "Ready check##clientflashready",
            configuration.ClientFlashOnReadyCheck,
            v => configuration.ClientFlashOnReadyCheck = v);

        ConfigCheckbox(
            "Countdown started##clientflashcountdown",
            configuration.ClientFlashOnCountdown,
            v => configuration.ClientFlashOnCountdown = v);

        ConfigCheckbox(
            "Alarm##clientflashalarm",
            configuration.ClientFlashOnAlarm,
            v => configuration.ClientFlashOnAlarm = v);

        ConfigCheckbox(
            "In combat##clientflashcombat",
            configuration.ClientFlashOnCombat,
            v => configuration.ClientFlashOnCombat = v);

        SubsectionLabel("Media controls", "Control what is playing on your PC, like Spotify or a browser.");

        ConfigCheckbox(
            "Enable media controls##mediaenabled",
            configuration.MediaEnabled,
            v => configuration.MediaEnabled = v,
            "Adds /media for a small player window. /media next, prev, toggle and now also work in macros.");

        if (configuration.MediaEnabled && mediaHandler is { IsAvailable: false })
            Ui.DimmedTextWrapped("Windows media sessions are not available here (for example under Wine).");

        ImGui.BeginDisabled(!configuration.MediaEnabled);
        NestedLabel("Experience bar");
        ImGui.Indent(NestedIndent);
        ConfigCheckbox(
            "Show song on the experience bar##mediaexpbar",
            configuration.MediaExpBarEnabled,
            v => configuration.MediaExpBarEnabled = v,
            "Turns the bar into a small player while something plays. Click or drag the bar to seek.");

        ImGui.BeginDisabled(!configuration.MediaExpBarEnabled);
        MediaBarItemRow("Song##mediabarsong", configuration.MediaBarShowSong, v => configuration.MediaBarShowSong = v,
            configuration.MediaBarSongSlot, v => configuration.MediaBarSongSlot = v);
        MediaBarItemRow("Time##mediabartime", configuration.MediaBarShowTime, v => configuration.MediaBarShowTime = v,
            configuration.MediaBarTimeSlot, v => configuration.MediaBarTimeSlot = v);
        MediaBarItemRow("Volume##mediabarvolume", configuration.MediaBarShowVolume, v => configuration.MediaBarShowVolume = v,
            configuration.MediaBarVolumeSlot, v => configuration.MediaBarVolumeSlot = v);
        MediaBarItemRow("Media buttons##mediabarcontrols", configuration.MediaBarShowControls, v => configuration.MediaBarShowControls = v,
            configuration.MediaBarControlsSlot, v => configuration.MediaBarControlsSlot = v);

        // The game's own line cannot move, so it gets the checkbox and a note where the picker would be
        var column = ImGui.GetCursorPosX() + 150f;
        ConfigCheckbox("Job and EXP##mediabarjob", configuration.MediaBarShowJob, v => configuration.MediaBarShowJob = v);
        ImGui.SameLine(column);
        Ui.DimmedText("Bottom left, the game's own line");
        ImGui.EndDisabled();
        ImGui.Unindent(NestedIndent);

        NestedLabel("Song in server bar");
        ImGui.Indent(NestedIndent);
        ConfigCheckbox(
            "Show current song in server bar##mediadtr",
            configuration.MediaDtrEnabled,
            v => configuration.MediaDtrEnabled = v,
            "Click the entry in-game to open the media player.");

        ImGui.BeginDisabled(!configuration.MediaDtrEnabled);
        ConfigInputText("Song text##mediadtrformat", configuration.MediaDtrFormat,
            v => configuration.MediaDtrFormat = v, width: 240,
            hint: $"(empty = {Configuration.DefaultMediaDtrFormat})",
            desc: "Format of the song entry, using <song>, <artist>, <app> and <time>.");
        RowGap(0);

        var tagsHelper = "Tags: <song> | <artist> | <app> | <time>";
        if (mediaHandler?.Current is { Title.Length: > 0 } song)
            Ui.DimmedText($"{tagsHelper}\nPreview: {MediaDtrHandler.Format(configuration.MediaDtrFormat, song)}");
        else
            Ui.DimmedText(tagsHelper);
        ImGui.EndDisabled();
        ImGui.Unindent(NestedIndent);
        ImGui.EndDisabled();

        SubsectionLabel("FPS");

        NestedLabel("Server bar");
        ImGui.Indent(NestedIndent);
        ConfigCheckbox(
            "Show FPS in server bar##serverinfofps",
            configuration.ServerInfoFpsEnabled,
            v => configuration.ServerInfoFpsEnabled = v,
            "Left click opens the FPS chart, right click toggles the FPS limit. Turns green while a limit is holding.");

        ImGui.BeginDisabled(!configuration.ServerInfoFpsEnabled);
        ConfigCheckbox(
            "Live FPS##serverinfofpslive",
            configuration.ServerInfoFpsLive,
            v => configuration.ServerInfoFpsLive = v,
            "Updates four times a second instead of once.");
        ImGui.EndDisabled();
        ImGui.Unindent(NestedIndent);

        NestedLabel("Limits");
        ImGui.Indent(NestedIndent);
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
        ImGui.Unindent(NestedIndent);

        NestedLabel("Physics");
        ImGui.Indent(NestedIndent);
        ConfigCheckbox(
            "High FPS physics fix##physicsenable",
            physicsHandler.IsEnabled,
            v => { configuration.PhysicsEnabled = v; physicsHandler.SetEnabled(v); },
            "Limits physics updates to a target FPS so hair/cloth physics behave correctly at high frame rates.");

        ImGui.BeginDisabled(!physicsHandler.IsEnabled);
        ConfigSliderInt("Physics FPS##physicsfps", (int)configuration.PhysicsTargetFps, 1, 120,
            v => { configuration.PhysicsTargetFps = Math.Clamp(v, 1, 240); physicsHandler.Recalculate(); },
            hint: "(default 60)");
        ImGui.EndDisabled();
        ImGui.Unindent(NestedIndent);

        SubsectionLabel("Anti-AFK");
        ConfigCheckbox(
            "Enable anti-AFK##antiafk",
            configuration.AntiAfkEnabled,
            v =>
            {
                configuration.AntiAfkEnabled = v;
                antiAfkHandler.SetEnabled(v);
            },
            "Periodically presses LCtrl when the AFK timer exceeds the threshold to prevent being kicked.");

        ConfigCheckbox(
            "Respect manual /afk##antiafkrespect",
            configuration.AntiAfkRespectManualAfk,
            v => configuration.AntiAfkRespectManualAfk = v,
            "Pauses anti-AFK while you are marked away with the /afk command, so you can go AFK on purpose.");

        ConfigSliderInt("AFK timer threshold (s)##antiafklimit", configuration.AntiAfkTimerLimit, 5, 60,
            v => configuration.AntiAfkTimerLimit = v,
            hint: "(default 30)");

        EndSection(10);
    }

    private static readonly string[] PingDisplayModes = ["Last ping", "Average ping", "Both"];

    private static readonly string[] DisableRenderModes = ["When unfocused", "Always"];

    private static readonly string[] MediaBarSlots = ["Top left", "Top right", "Bottom left", "Bottom right"];

    // A show checkbox with its corner picker beside it; the pickers line up in one column
    private void MediaBarItemRow(string label, bool shown, Action<bool> setShown, MediaBarSlot slot, Action<MediaBarSlot> setSlot)
    {
        var column = ImGui.GetCursorPosX() + 150f;
        ConfigCheckbox(label, shown, setShown);
        ImGui.SameLine(column);
        ImGui.BeginDisabled(!shown);
        ConfigCombo($"##{label[(label.IndexOf("##", StringComparison.Ordinal) + 2)..]}slot", (int)slot, MediaBarSlots,
            v => setSlot((MediaBarSlot)v), width: 130, padding: false);
        ImGui.EndDisabled();
    }
}
