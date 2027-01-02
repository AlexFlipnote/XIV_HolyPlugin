using System.Numerics;
using Dalamud.Bindings.ImGui;
using Dalamud.Interface;

namespace HoliestFluffiness.Windows;

public partial class ConfigWindow
{
    private void DrawSocialSection()
    {
        BeginSection("Social", "Nearby players, targeting tracker, pats and hugs, commendation sounds, and nameplate tweaks.", filter: true);

        if (BeginFeatureGroup("Nearby players", "A window listing every player around you. Open or close it with the /nearby command.",
                configuration.NearbyDtrEnabled, configuration.NearbyHideInCombat, configuration.NearbyHideInDuty,
                configuration.NearbyFilterAfk, configuration.NearbyFilterLowLevel, configuration.NearbyColorJobs))
        {
            ConfigCheckbox(
                "Show nearby player count in server bar##nearbydtr",
                configuration.NearbyDtrEnabled,
                v => configuration.NearbyDtrEnabled = v,
                "Click the entry in-game to open the nearby players window.");

            ConfigCheckbox(
                "Hide while in combat##nearbyhidecombat",
                configuration.NearbyHideInCombat,
                v => configuration.NearbyHideInCombat = v,
                "Hides the window automatically whenever you are in combat, and shows it again once combat ends.");

            ConfigCheckbox(
                "Hide while in duty##nearbyhideduty",
                configuration.NearbyHideInDuty,
                v => configuration.NearbyHideInDuty = v,
                "Hides the window while you are inside an instanced duty (dungeon, trial, raid, etc.).");

            ConfigCheckbox(
                "Filter AFK players##nearbyafk",
                configuration.NearbyFilterAfk,
                v => configuration.NearbyFilterAfk = v,
                "Leaves players flagged as Away from Keyboard out of the list.");

            ConfigCheckbox(
                "Filter low-level players (≤ 3)##nearbylowlevel",
                configuration.NearbyFilterLowLevel,
                v => configuration.NearbyFilterLowLevel = v,
                "Hides level 3 and below characters, usually brand new alts or throwaway characters.");

            ConfigCheckbox(
                "Colour job names by role##nearbycolorjobs",
                configuration.NearbyColorJobs,
                v => configuration.NearbyColorJobs = v,
                "Colours the job column by role: tanks blue, healers green, DPS red, everything else grey.");

            ConfigCheckbox(
                "Debug: add yourself to nearby list##nearbydebugself",
                configuration.NearbyDebugSelf,
                v => configuration.NearbyDebugSelf = v);
            ImGui.SameLine(0, 12);
            ImGui.BeginDisabled(!configuration.NearbyDebugSelf);
            var debugSelfAsModes = new[] { "as Normal", "as Friend", "as FC member", "as Party member", "as Targeting you" };
            ConfigCombo("##nearbydebugselfa", configuration.NearbyDebugSelfAs, debugSelfAsModes,
                v => configuration.NearbyDebugSelfAs = v, width: 140, padding: false,
                title: "Nearby: debug self display mode");
            ImGui.EndDisabled();
            EndFeature();
        }

        if (BeginFeatureGroup("Players on the map",
                "Dots on the minimap for the people around you. Hover one to see who it is and focus them, click to lock that, same as in the nearby list. Hovering someone in the list highlights them on the map. Only reaches as far as the game loads players. " +
                "Your party is left out since the game shows them already, and it's always off in PvP.",
                configuration.NearbyMinimapFriends, configuration.NearbyMinimapFc, configuration.NearbyMinimapOthers,
                configuration.NearbyMinimapTargeting, configuration.NearbyBigMapEnabled, configuration.NearbyMinimapHideInCombat))
        {
            ConfigCheckbox("Show friends##nearbymapfriends", configuration.NearbyMinimapFriends,
                v => configuration.NearbyMinimapFriends = v);
            ConfigCheckbox("Show FC members##nearbymapfc", configuration.NearbyMinimapFc,
                v => configuration.NearbyMinimapFc = v);
            ConfigCheckbox("Show everyone else##nearbymapothers", configuration.NearbyMinimapOthers,
                v => configuration.NearbyMinimapOthers = v,
                "The AFK and low-level filters from Nearby players count here too.");
            ConfigCheckbox("Show people targeting me##nearbymaptargeting", configuration.NearbyMinimapTargeting,
                v => configuration.NearbyMinimapTargeting = v,
                "Gives anyone targeting you their own colour, even if they're a friend or FC member. Works without the other groups ticked.");

            ImGui.BeginDisabled(!configuration.NearbyMinimapAny);
            ConfigCheckbox("Also show on the big map##nearbybigmap", configuration.NearbyBigMapEnabled,
                v => configuration.NearbyBigMapEnabled = v,
                "The same dots on the full map, while it shows the area you are in.");
            ConfigCheckbox("Hide dots while in combat##nearbymapcombat", configuration.NearbyMinimapHideInCombat,
                v => configuration.NearbyMinimapHideInCombat = v);
            ImGui.EndDisabled();

            NestedLabel("Colours",
                "Friend and FC colours are used for both names in the nearby list and dots on the map. Everyone else, targeting me and highlight are only for the map, and so are the sizes.");
            ImGui.Indent(NestedIndent);

            SectionRow();
            ConfigColorEdit4("Party##nearbycolparty", configuration.NearbyColParty, v => configuration.NearbyColParty = v,
                desc: "Names in the nearby list only, the game already shows your party on the map.", title: "Nearby colour: party");
            ConfigColorSize("Friend##nearbycolorfriend", configuration.NearbyColFriend, v => configuration.NearbyColFriend = v,
                configuration.NearbyMapSizeFriend ?? configuration.NearbyMinimapDotSize, 2, 12,
                v => configuration.NearbyMapSizeFriend = v, configuration.NearbyMinimapFriends, title: "Nearby colour and dot size: friends");
            ConfigColorSize("Same FC##nearbycolorfc", configuration.NearbyColLocalFc, v => configuration.NearbyColLocalFc = v,
                configuration.NearbyMapSizeFc ?? configuration.NearbyMinimapDotSize, 2, 12,
                v => configuration.NearbyMapSizeFc = v, configuration.NearbyMinimapFc, title: "Nearby colour and dot size: FC members");
            ConfigColorSize("Everyone else##nearbymapcolother", configuration.NearbyMinimapColOther, v => configuration.NearbyMinimapColOther = v,
                configuration.NearbyMapSizeOther ?? configuration.NearbyMinimapDotSize, 2, 12,
                v => configuration.NearbyMapSizeOther = v, configuration.NearbyMinimapOthers, title: "Map dot colour and size: everyone else");
            ConfigColorSize("Targeting me##nearbymapcoltargeting", configuration.NearbyMapColTargeting, v => configuration.NearbyMapColTargeting = v,
                configuration.NearbyMapSizeTargeting ?? configuration.NearbyMinimapDotSize, 2, 12,
                v => configuration.NearbyMapSizeTargeting = v, configuration.NearbyMinimapTargeting, title: "Map dot colour and size: targeting me");
            ConfigColorSize("Highlight##nearbymapcolhighlight", configuration.NearbyMapColHighlight, v => configuration.NearbyMapColHighlight = v,
                configuration.NearbyMapSizeHighlight ?? configuration.NearbyMinimapDotSize, 2, 12,
                v => configuration.NearbyMapSizeHighlight = v, configuration.NearbyMinimapAny, title: "Map dot colour and size: hovered or locked");

            RowGap();
            using (ButtonStyle())
            {
                if (Widgets.Button(FontAwesomeIcon.Undo, "Set to default##nearbycoldefault"))
                {
                    configuration.NearbyColParty         = Configuration.DefaultNearbyColParty;
                    configuration.NearbyColFriend        = Configuration.DefaultNearbyColFriend;
                    configuration.NearbyColLocalFc       = Configuration.DefaultNearbyColLocalFc;
                    configuration.NearbyMinimapColOther  = Configuration.DefaultNearbyColOther;
                    configuration.NearbyMapColTargeting  = Configuration.DefaultNearbyColTargeting;
                    configuration.NearbyMapColHighlight  = Configuration.DefaultNearbyColHighlight;
                    configuration.NearbyMinimapDotSize   = Configuration.DefaultNearbyDotSize;
                    configuration.NearbyMapSizeFriend    = null;
                    configuration.NearbyMapSizeFc        = null;
                    configuration.NearbyMapSizeOther     = null;
                    configuration.NearbyMapSizeTargeting = null;
                    configuration.NearbyMapSizeHighlight = null;
                    configuration.Save();
                }
            }
            ImGui.Unindent(NestedIndent);
            EndFeature();
        }

        if (BeginFeature("Targeting you##nearbytargeters", configuration.NearbyShowTargeters,
                v => configuration.NearbyShowTargeters = v,
                "Adds a Target History panel to the nearby window listing players who currently have you targeted, plus a log of who did recently."))
        {
            ImGui.BeginDisabled(!configuration.NearbyShowTargeters);

            ConfigCheckbox(
                "Debug: Track yourself##nearbytracksself",
                configuration.NearbyTargeterTrackSelf,
                v => configuration.NearbyTargeterTrackSelf = v,
                "Counts targeting your own character (via focus target on yourself) as a targeter, for previewing the panel.");

            ConfigCheckbox(
                "Mark targeting you in-world##nearbymarktargeting",
                configuration.NearbyMarkTargeting,
                v => configuration.NearbyMarkTargeting = v,
                "Draws a coloured dot over anyone currently targeting you, so you can spot them in the world.");

            ImGui.BeginDisabled(!configuration.NearbyMarkTargeting);
            ConfigColorSize("Mark##nearbymarkcol", configuration.NearbyMarkTargetingColour, v => configuration.NearbyMarkTargetingColour = v,
                configuration.NearbyMarkTargetingSize, 1, 20,
                v => configuration.NearbyMarkTargetingSize = v, title: "Targeting mark colour and size");
            ImGui.EndDisabled();

            ConfigCheckbox(
                "Play sound when someone targets you##nearbysound",
                configuration.NearbyTargeterSound,
                v => configuration.NearbyTargeterSound = v,
                "Plays the sound below each time a new player starts targeting you.");

            ImGui.Dummy(new Vector2(0, 2));
            ImGui.BeginDisabled(!configuration.NearbyTargeterSound);
            DrawSoundPicker(
                "nearbytargeter", "Targeting sound",
                SoundEngine.Bundled(SoundPaths.Targeted),
                configuration.NearbyTargeterSoundPath,
                configuration.NearbyTargeterSoundVolume,
                p => { configuration.NearbyTargeterSoundPath   = p; configuration.Save(); },
                v => configuration.NearbyTargeterSoundVolume = v);
            ImGui.EndDisabled();
            ImGui.EndDisabled();
            EndFeature();
        }

        DrawPatSettings();

        if (BeginFeature("Commendation sounds##commendation", configuration.CommendationEnabled,
                v => configuration.CommendationEnabled = v,
                "Plays a sound when you receive commendations after a duty, based on how many you received."))
        {
            ImGui.BeginDisabled(!configuration.CommendationEnabled);

            NestedLabel("1/3 commends");
            ImGui.Indent(NestedIndent);
            DrawSoundPicker(
                "commendot", "Commendation sound: 1/3",
                SoundEngine.Bundled(SoundPaths.CommendOneThird),
                configuration.CommendationOneThirdPath,
                configuration.CommendationOneThirdVolume,
                p => { configuration.CommendationOneThirdPath   = p; configuration.Save(); },
                v => configuration.CommendationOneThirdVolume = v);
            ImGui.Unindent(NestedIndent);

            NestedLabel("2/3 commends");
            ImGui.Indent(NestedIndent);
            DrawSoundPicker(
                "commendtt", "Commendation sound: 2/3",
                SoundEngine.Bundled(SoundPaths.CommendTwoThirds),
                configuration.CommendationTwoThirdsPath,
                configuration.CommendationTwoThirdsVolume,
                p => { configuration.CommendationTwoThirdsPath   = p; configuration.Save(); },
                v => configuration.CommendationTwoThirdsVolume = v);
            ImGui.Unindent(NestedIndent);

            NestedLabel("3/3 commends");
            ImGui.Indent(NestedIndent);
            DrawSoundPicker(
                "commendth", "Commendation sound: 3/3",
                SoundEngine.Bundled(SoundPaths.CommendThreeThirds),
                configuration.CommendationThreeThirdsPath,
                configuration.CommendationThreeThirdsVolume,
                p => { configuration.CommendationThreeThirdsPath   = p; configuration.Save(); },
                v => configuration.CommendationThreeThirdsVolume = v);
            ImGui.Unindent(NestedIndent);

            NestedLabel("All 7 (full party)");
            ImGui.Indent(NestedIndent);
            DrawSoundPicker(
                "commendas", "Commendation sound: all 7 (full party)",
                SoundEngine.Bundled(SoundPaths.CommendAllSeven),
                configuration.CommendationAllSevenPath,
                configuration.CommendationAllSevenVolume,
                p => { configuration.CommendationAllSevenPath   = p; configuration.Save(); },
                v => configuration.CommendationAllSevenVolume = v);
            ImGui.Unindent(NestedIndent);

            ImGui.EndDisabled();
            EndFeature();
        }

        Feature("Home world on nameplates##dynamictraveler", configuration.DynamicTravelerEnabled,
            v => configuration.DynamicTravelerEnabled = v,
            "Replaces the Wanderer / Traveller FC tags on cross-world nameplates with the player's home world.");

        Feature("Blacklist in right-click menu##blacklistctx", configuration.BlacklistContextMenuEnabled,
            v => configuration.BlacklistContextMenuEnabled = v,
            "Right-clicking a player in the world, or on the target / focus target bar, offers to blacklist them without waiting for them to speak in chat.");

        EndSection(10);
    }
}
