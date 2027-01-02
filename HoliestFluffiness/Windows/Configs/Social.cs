using Dalamud.Bindings.ImGui;
using Dalamud.Interface;

namespace HoliestFluffiness.Windows;

public partial class ConfigWindow
{
    private void DrawSocialSection()
    {
        BeginSection("Social", "Nearby players, targeting tracker, pats and hugs, commendation sounds, and nameplate tweaks.", filter: true);

        if (BeginFeatureGroup("Nearby players", "Everyone around you, in a list you open with /nearby and as dots on the map.",
                configuration.NearbyDtrEnabled, configuration.NearbyHideInCombat, configuration.NearbyHideInDuty,
                configuration.NearbyFilterAfk, configuration.NearbyFilterLowLevel, configuration.NearbyColorJobs,
                configuration.NearbyMinimapFriends, configuration.NearbyMinimapFc, configuration.NearbyMinimapOthers,
                configuration.NearbyMinimapTargeting, configuration.NearbyBigMapEnabled, configuration.NearbyMinimapHideInCombat))
        {
            ConfigCheckbox(
                "Filter AFK players##nearbyafk",
                configuration.NearbyFilterAfk,
                v => configuration.NearbyFilterAfk = v,
                "Leaves players flagged as Away from Keyboard out of the list and off the map.");

            ConfigCheckbox(
                "Filter low-level players (≤ 3)##nearbylowlevel",
                configuration.NearbyFilterLowLevel,
                v => configuration.NearbyFilterLowLevel = v,
                "Hides level 3 and below characters, usually brand new alts or throwaway characters.");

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

            SubsectionLabel("Nearby list");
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
                "Colour job names by role##nearbycolorjobs",
                configuration.NearbyColorJobs,
                v => configuration.NearbyColorJobs = v,
                "Colours the job column by role: tanks blue, healers green, DPS red, everything else grey.");

            SubsectionLabel("Players on the map",
                "Dots on the minimap for the people around you. Hover one to see who it is and focus them, click to lock that, same as in the list. Hovering someone in the list highlights them on the map. Only reaches as far as the game loads players. " +
                "Your party is left out since the game shows them already, and it's always off in PvP.");
            ConfigCheckbox("Show friends##nearbymapfriends", configuration.NearbyMinimapFriends,
                v => configuration.NearbyMinimapFriends = v);
            ConfigCheckbox("Show FC members##nearbymapfc", configuration.NearbyMinimapFc,
                v => configuration.NearbyMinimapFc = v);
            ConfigCheckbox("Show everyone else##nearbymapothers", configuration.NearbyMinimapOthers,
                v => configuration.NearbyMinimapOthers = v);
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

            SubsectionLabel("Colours",
                "Friend and FC colours count for both the list and the map. Party is only for the list, the rest and all the sizes are only for the map.");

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

            ConfigSound("Play sound##nearbysound", "Play sound when someone targets you",
                "Plays each time a new player starts targeting you.",
                configuration.NearbyTargeterSound, v => configuration.NearbyTargeterSound = v, SoundEngine.Bundled(SoundPaths.Targeted),
                configuration.NearbyTargeterSoundPath, p => configuration.NearbyTargeterSoundPath = p,
                configuration.NearbyTargeterSoundVolume, v => configuration.NearbyTargeterSoundVolume = v);
            ImGui.EndDisabled();
            EndFeature();
        }

        DrawPatSettings();

        if (BeginFeature("Commendation sounds##commendation", configuration.CommendationEnabled,
                v => configuration.CommendationEnabled = v,
                "Plays a sound when you receive commendations after a duty, based on how many you received."))
        {
            ImGui.BeginDisabled(!configuration.CommendationEnabled);

            ConfigSound("1/3 commends##commendot", "Commendation sound: 1/3",
                "Up to a third of the people you were matched with commended you.",
                true, null, SoundEngine.Bundled(SoundPaths.CommendOneThird),
                configuration.CommendationOneThirdPath, p => configuration.CommendationOneThirdPath = p,
                configuration.CommendationOneThirdVolume, v => configuration.CommendationOneThirdVolume = v);
            ConfigSound("2/3 commends##commendtt", "Commendation sound: 2/3",
                "More than a third of them, up to two thirds.",
                true, null, SoundEngine.Bundled(SoundPaths.CommendTwoThirds),
                configuration.CommendationTwoThirdsPath, p => configuration.CommendationTwoThirdsPath = p,
                configuration.CommendationTwoThirdsVolume, v => configuration.CommendationTwoThirdsVolume = v);
            ConfigSound("3/3 commends##commendth", "Commendation sound: 3/3",
                "More than two thirds of them.",
                true, null, SoundEngine.Bundled(SoundPaths.CommendThreeThirds),
                configuration.CommendationThreeThirdsPath, p => configuration.CommendationThreeThirdsPath = p,
                configuration.CommendationThreeThirdsVolume, v => configuration.CommendationThreeThirdsVolume = v);
            ConfigSound("All 7 (full party)##commendas", "Commendation sound: all 7 (full party)",
                "All seven others in a full party.",
                true, null, SoundEngine.Bundled(SoundPaths.CommendAllSeven),
                configuration.CommendationAllSevenPath, p => configuration.CommendationAllSevenPath = p,
                configuration.CommendationAllSevenVolume, v => configuration.CommendationAllSevenVolume = v);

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
