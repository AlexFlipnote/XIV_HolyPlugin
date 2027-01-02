using System.Collections.Generic;
using System.Numerics;
using Dalamud.Bindings.ImGui;
using Dalamud.Interface;
using HoliestFluffiness.Handlers;

namespace HoliestFluffiness.Windows;

public partial class ConfigWindow
{
    private readonly CombatHitHandler combatHitHandler;

    private readonly RaiseCleanseOverlay raiseCleanseOverlay;

    private readonly PvpKillHandler pvpKillHandler;

    private void DrawCombatSection()
    {
        BeginSection("Combat", "Party helpers, gear and food reminders, and hit feedback.", filter: true);

        if (BeginFeatureGroup("Repair",
                "Adds a debuff icon to Status (Other) when your gear durability drops below a threshold. " +
                "Critical takes priority over Low, only one icon appears at a time.",
                configuration.RepairLowEnabled, configuration.RepairCriticalEnabled))
        {
            const string repairLowDesc = "Shows: \"Gear at X%, consider repairing\"";
            ImGui.BeginGroup();
            ConfigCheckbox(
                "##repairlowcheck",
                configuration.RepairLowEnabled,
                v => configuration.RepairLowEnabled = v);

            ImGui.SameLine();
            ConfigSliderFloat("Low threshold##repairlowthr", configuration.RepairLowThreshold, 1f, 100f,
                v => configuration.RepairLowThreshold = v, width: 200, format: "%.0f%%");

            SectionRow();
            Ui.DimmedText(repairLowDesc);
            ImGui.EndGroup();
            Anchor("repairlow", "Low gear repair threshold", repairLowDesc);

            ImGui.Dummy(new Vector2(0, 4));

            const string repairCritDesc = "Shows: \"Gear really damaged (X%), repair now!!\"";
            ImGui.BeginGroup();
            ConfigCheckbox(
                "##repaircritcheck",
                configuration.RepairCriticalEnabled,
                v => configuration.RepairCriticalEnabled = v);

            ImGui.SameLine();
            ConfigSliderFloat("Critical threshold##repaircritthr", configuration.RepairCriticalThreshold, 1f, 100f,
                v => configuration.RepairCriticalThreshold = v, width: 200, format: "%.0f%%");

            SectionRow();
            Ui.DimmedText(repairCritDesc);
            ImGui.EndGroup();
            Anchor("repaircrit", "Critical gear repair threshold", repairCritDesc);

            ImGui.Dummy(new Vector2(0, 8));

            SectionRow();
            var testing = repairHandler.TestPct.HasValue;
            using (ButtonStyle())
            {
                if (Widgets.Button(testing ? FontAwesomeIcon.Stop : FontAwesomeIcon.Play, testing ? "Stop testing##repairtest" : "Test at 69%##repairtest"))
                    repairHandler.TestPct = testing ? null : 69f;
            }
            ImGui.SameLine();
            Ui.DimmedText("Simulates 69% gear condition to preview the debuff icon.");
            EndFeature();
        }

        if (BeginFeatureGroup("Food check",
                "Warns when party members are missing or running low on food. Triggers automatically on ready check and countdown start. " +
                "You can also use '/hf foodcheck' or '/foodcheck' to check on demand.",
                configuration.FoodCheckEcho, configuration.FoodCheckHighlight, configuration.FoodCheckSound))
        {
            SectionRow();
            using (ButtonStyle())
            {
                if (Widgets.Button(FontAwesomeIcon.Play, "Test food check##foodchecktest"))
                    foodCheckHandler?.ForceCheck();
            }
            ImGui.SameLine();

            ConfigSliderInt("Notify when food below (minutes)##foodcheckthreshold",
                configuration.FoodCheckThreshold, 1, 60,
                v => configuration.FoodCheckThreshold = v, width: 150, hint: "(default 15)");

            NestedLabel("How to warn you");
            ImGui.Indent(NestedIndent);
            ConfigCheckbox(
                "Echo to chat##foodcheckecho",
                configuration.FoodCheckEcho,
                v => configuration.FoodCheckEcho = v,
                "Prints a /echo message listing party members with missing or low food");

            ConfigCheckbox(
                "Highlight on party frame##foodcheckhighlight",
                configuration.FoodCheckHighlight,
                v => { configuration.FoodCheckHighlight = v; if (!v) foodCheckHandler?.Invalidate(); },
                "Overlays a highlight on the party list of member(s) with missing or low food");

            ConfigCheckbox(
                "Play sound##foodchecksound",
                configuration.FoodCheckSound,
                v => configuration.FoodCheckSound = v,
                "Plays a sound notification when someone is missing or has low food");

            ImGui.Dummy(new Vector2(0, 2));
            ImGui.BeginDisabled(!configuration.FoodCheckSound);
            DrawSoundPicker(
                "foodcheck", "Food check sound",
                SoundEngine.Bundled(SoundPaths.FoodCheck),
                configuration.FoodCheckSoundPath,
                configuration.FoodCheckSoundVolume,
                p => { configuration.FoodCheckSoundPath   = p; configuration.Save(); },
                v => configuration.FoodCheckSoundVolume = v);
            ImGui.EndDisabled();
            ImGui.Unindent(NestedIndent);

            NestedLabel("Duty scope",
                "Where it checks by itself. Combine freely, at least one must be ticked.");
            ImGui.Indent(NestedIndent);
            ConfigCheckbox(
                "High-end duty##foodscopehighend",
                configuration.FoodCheckScopeHighEnd,
                v => configuration.FoodCheckScopeHighEnd = v,
                "Ultimate, current savage/unreal");

            ConfigCheckbox(
                "Any savage##foodscopesavage",
                configuration.FoodCheckScopeSavage,
                v => configuration.FoodCheckScopeSavage = v,
                "High-end, current and old savage, regardless");

            ConfigCheckbox(
                "Any extreme##foodscopeextreme",
                configuration.FoodCheckScopeExtreme,
                v => configuration.FoodCheckScopeExtreme = v,
                "High-end, current and old extreme, regardless");

            ConfigCheckbox(
                "Any content##foodscopeany",
                configuration.FoodCheckScopeAny,
                v => configuration.FoodCheckScopeAny = v,
                "You're crazy if you pick this...");
            ImGui.Unindent(NestedIndent);
            EndFeature();
        }

        if (BeginFeatureGroup("Ready check", "Shows who is ready and who is not.",
                configuration.ReadyCheckShowNames, configuration.ReadyCheckDrawOverlay))
        {
            ConfigCheckbox(
                "Show names in chat##rcnames",
                configuration.ReadyCheckShowNames,
                v => configuration.ReadyCheckShowNames = v,
                "Prints who is not ready after a ready check");

            ConfigCheckbox(
                "Draw ready check overlay##rcoverlay",
                configuration.ReadyCheckDrawOverlay,
                v => configuration.ReadyCheckDrawOverlay = v,
                "Shows ready/not-ready icons on the party list");

            ImGui.BeginDisabled(!configuration.ReadyCheckDrawOverlay);

            ConfigSliderInt("Clear after (s)##rcclear", configuration.ReadyCheckClearAfterSeconds, 1, 60,
                v => configuration.ReadyCheckClearAfterSeconds = v,
                hint: "(default 10)");

            RowGap();
            using (ButtonStyle())
            {
                if (Widgets.Button(FontAwesomeIcon.Play, "Test overlay##rctest"))
                    readyCheckHandler.Simulate();
            }
            ImGui.SameLine();
            Ui.DimmedText("Simulates a ready check for 1 second");
            ImGui.EndDisabled();
            EndFeature();
        }

        if (BeginFeatureGroup("Raise and cleanse", "Highlights party list members who need a raise or a cleanse. A simple take on RezPls.",
                configuration.RaiseIndicatorEnabled, configuration.CleanseIndicatorEnabled))
        {
            ConfigCheckbox(
                "Highlight raises##raiseindicator",
                configuration.RaiseIndicatorEnabled,
                v => configuration.RaiseIndicatorEnabled = v,
                "Marks dead members who are already raised or being raised, and warns when your own raise is a redundant cast.");

            ConfigCheckbox(
                "Highlight cleansable debuffs##cleanseindicator",
                configuration.CleanseIndicatorEnabled,
                v => configuration.CleanseIndicatorEnabled = v,
                "Marks members carrying a debuff that Esuna can remove.");

            ImGui.BeginDisabled(!configuration.RaiseIndicatorEnabled && !configuration.CleanseIndicatorEnabled);
            ConfigCheckbox(
                "Only on jobs that can use them##raisecleansejob",
                configuration.RaiseCleanseOwnJobOnly,
                v => configuration.RaiseCleanseOwnJobOnly = v,
                "Hides each highlight unless your current job can raise or cleanse.");
            ImGui.EndDisabled();

            ImGui.Dummy(new Vector2(0, 4));
            ConfigCheckbox(
                "Enable debug##raisecleansedebug",
                raiseCleanseOverlay.DebugEnabled,
                v => raiseCleanseOverlay.DebugEnabled = v);
            ImGui.SameLine(0, 12);
            ImGui.BeginDisabled(!raiseCleanseOverlay.DebugEnabled);
            ConfigCombo("##raisecleansedebugstate", (int)raiseCleanseOverlay.DebugState, RaiseCleanseOverlay.StateNames,
                v => raiseCleanseOverlay.DebugState = (RaiseCleanseState)v, width: 140, padding: false,
                title: "Raise and cleanse: debug preview");
            ImGui.EndDisabled();
            ImGui.SameLine();
            Ui.DimmedText("Previews on the top party list row, not saved");

            NestedLabel("Colours");
            ImGui.Indent(NestedIndent);
            SectionRow();
            ConfigColorEdit4("Already raised##raisecolraised", configuration.RaiseColRaised, v => configuration.RaiseColRaised = v);
            SectionRow();
            ConfigColorEdit4("Being raised##raisecolraising", configuration.RaiseColRaising, v => configuration.RaiseColRaising = v);
            SectionRow();
            ConfigColorEdit4("Redundant cast##raisecolredundant", configuration.RaiseColRedundant, v => configuration.RaiseColRedundant = v);
            SectionRow();
            ConfigColorEdit4("Needs cleanse##raisecolcleanse", configuration.RaiseColCleanse, v => configuration.RaiseColCleanse = v);

            RowGap();
            using (ButtonStyle())
            {
                if (Widgets.Button(FontAwesomeIcon.Undo, "Set to default##raisecoldefault"))
                {
                    configuration.RaiseColRaised    = Configuration.DefaultRaiseColRaised;
                    configuration.RaiseColRaising   = Configuration.DefaultRaiseColRaising;
                    configuration.RaiseColRedundant = Configuration.DefaultRaiseColRedundant;
                    configuration.RaiseColCleanse   = Configuration.DefaultRaiseColCleanse;
                    configuration.Save();
                }
            }
            ImGui.Unindent(NestedIndent);
            EndFeature();
        }

        DrawCombatHitSettings();
        DrawPvpKillSettings();

        EndSection(10);
    }

    // Name and a short "how to get it" line per callout id; {0} is the streak window in seconds
    private static readonly Dictionary<string, (string Name, string Desc)> PvpKillCalloutInfo = new()
    {
        ["kill"]          = ("Enemy Slain",   "A kill that earns nothing else"),
        ["double_kill"]   = ("Double Kill",   "2 kills within {0}s"),
        ["triple_kill"]   = ("Triple Kill",   "3 kills within {0}s"),
        ["quadra_kill"]   = ("Quadra Kill",   "4 kills within {0}s"),
        ["penta_kill"]    = ("Penta Kill",    "5 kills (5th within 30s)"),
        ["killing_spree"] = ("Killing Spree", "3 kills without dying"),
        ["rampage"]       = ("Rampage",       "4 kills without dying"),
        ["unstoppable"]   = ("Unstoppable",   "5 kills without dying"),
        ["dominating"]    = ("Dominating",    "6 kills without dying"),
        ["godlike"]       = ("Godlike",       "7 kills without dying"),
        ["legendary"]     = ("Legendary",     "8+ kills without dying"),
        ["ace"]           = ("Ace",           "Whole enemy team down (CC)"),
        ["shutdown"]      = ("Shut Down",     "Kill a player on a spree"),
        ["first_blood"]   = ("First Blood",   "First kill of the match"),
    };

    // Where the Test buttons line up, measured from the checkbox
    private const float PvpKillTestColumn = 200f;
}
