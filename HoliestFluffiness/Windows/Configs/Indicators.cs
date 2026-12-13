using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Numerics;
using Dalamud.Bindings.ImGui;
using Dalamud.Interface.Utility.Raii;
using Dalamud.Game.Gui.FlyText;
using HoliestFluffiness.Handlers;

namespace HoliestFluffiness.Windows;

public partial class ConfigWindow
{
    private CombatHitHandler combatHitHandler = null!;
    internal void SetCombatHitHandler(CombatHitHandler handler) => combatHitHandler = handler;

    private RaiseCleanseOverlay raiseCleanseOverlay = null!;
    internal void SetRaiseCleanseOverlay(RaiseCleanseOverlay overlay) => raiseCleanseOverlay = overlay;

    private HideMpBarsHandler hideMpBarsHandler = null!;
    internal void SetHideMpBarsHandler(HideMpBarsHandler handler) => hideMpBarsHandler = handler;

    private ActionFadeHandler actionFadeHandler = null!;
    internal void SetActionFadeHandler(ActionFadeHandler handler) => actionFadeHandler = handler;

    private LocationDtrHandler locationDtrHandler = null!;
    internal void SetLocationDtrHandler(LocationDtrHandler handler) => locationDtrHandler = handler;

    private PvpKillHandler pvpKillHandler = null!;
    internal void SetPvpKillHandler(PvpKillHandler handler) => pvpKillHandler = handler;

    private void DrawIndicatorsSection()
    {
        BeginSection("Indicators", "Settings for in-game indicators and HUD additions.");

        ConfigCheckbox(
            "Enable cast bar aetheryte names##castbaraetheryte",
            configuration.CastBarAetheryteEnabled,
            v => configuration.CastBarAetheryteEnabled = v,
            "Replaces the generic cast bar text with the actual aetheryte name when using Teleport.");

        ConfigCheckbox(
            "Show duty queue timer##dutytimer",
            configuration.DutyTimerEnabled,
            v => configuration.DutyTimerEnabled = v,
            "Shows estimated remaining queue time in the duty ready check dialog.");

        ConfigCheckbox(
            "Hide hotbar lock##hotbarlock",
            configuration.HotbarLockHidden,
            v =>
            {
                configuration.HotbarLockHidden = v;
                if (!v) clientTweaksHandler?.RestoreHotbarLock();
            },
            "Hides the padlock icon on the action bar");

        // ── Location ──────────────────────────────────────────────────────────
        SubsectionLabel("Location", "Where you are, in the server info bar. Hover it for the full location.");

        ConfigCheckbox(
            "Show location in server bar##locationdtr",
            configuration.LocationDtrEnabled,
            v => configuration.LocationDtrEnabled = v,
            "Click the entry in-game to copy the location.");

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

        // ── Ward Info ──────────────────────────────────────────────────────────
        SubsectionLabel("Ward Info");

        ConfigCheckbox(
            "Show ward info panel##wardinfoenabled",
            configuration.WardInfoWindowEnabled,
            v => configuration.WardInfoWindowEnabled = v,
            "Docks a searchable, sortable plot table (owner/FC, price, availability) to the right of the " +
            "\"Select Residential Ward\" menu, and enables the /wardinfo (alias /wi) command that opens it " +
            "as its own standalone window. Also docks a lottery panel (entries, odds, \"Copy sale\") next to " +
            "\"For Sale\" placards that are selling via lottery. Session-only: never written to disk.");

        ImGui.BeginDisabled(!configuration.WardInfoWindowEnabled);
        ConfigCheckbox(
            "Auto-copy lottery sales##lotteryautocopy",
            configuration.LotteryAutoCopy,
            v => configuration.LotteryAutoCopy = v,
            "Copies the sale to your clipboard as soon as a lottery \"For Sale\" placard opens, same as " +
            "pressing \"Copy sale\". Overwrites whatever was on the clipboard.");
        RowGap();
        Ui.DimmedText("Auto districts to check:");
        DrawWardInfoAutoSweepCheckbox("Mist##wardinfoautosweepmist",
            configuration.WardInfoAutoSweepMist, v => configuration.WardInfoAutoSweepMist = v);
        DrawWardInfoAutoSweepCheckbox("The Lavender Beds##wardinfoautosweeplavenderbeds",
            configuration.WardInfoAutoSweepLavenderBeds, v => configuration.WardInfoAutoSweepLavenderBeds = v);
        DrawWardInfoAutoSweepCheckbox("The Goblet##wardinfoautosweepgoblet",
            configuration.WardInfoAutoSweepGoblet, v => configuration.WardInfoAutoSweepGoblet = v);
        DrawWardInfoAutoSweepCheckbox("Shirogane##wardinfoautosweepshirogane",
            configuration.WardInfoAutoSweepShirogane, v => configuration.WardInfoAutoSweepShirogane = v);
        DrawWardInfoAutoSweepCheckbox("Empyreum##wardinfoautosweepempyreum",
            configuration.WardInfoAutoSweepEmpyreum, v => configuration.WardInfoAutoSweepEmpyreum = v);

        ImGui.Dummy(new Vector2(0, 2));
        ConfigCheckbox(
            "Play sound when an apartment is found##wardinfoapartmentsound",
            configuration.WardInfoApartmentSound,
            v => configuration.WardInfoApartmentSound = v,
            "Plays a sound when \"Find apartment\" reaches a building with a vacant room.");

        ImGui.BeginDisabled(!configuration.WardInfoApartmentSound);
        DrawSoundPicker(
            "wardinfoapartment", "Apartment found sound",
            SoundEngine.Bundled(SoundPaths.ApartmentFound),
            configuration.WardInfoApartmentSoundPath,
            configuration.WardInfoApartmentSoundVolume,
            p => { configuration.WardInfoApartmentSoundPath = p; configuration.Save(); },
            v => configuration.WardInfoApartmentSoundVolume = v);
        ImGui.EndDisabled();
        ImGui.EndDisabled();

        // ── Fade ──────────────────────────────────────────────────────────────
        SubsectionLabel("Fade");

        ConfigCheckbox(
            "Fade loot button##lootfade",
            configuration.LootFadeEnabled,
            v => configuration.LootFadeEnabled = v,
            "Fades the loot roll window once you've rolled on everything available.");

        ImGui.BeginDisabled(!configuration.LootFadeEnabled);
        ConfigSliderFloat("Fade amount##lootfadeamount", configuration.LootFadePercent * 100f, 0f, 95f,
            v => configuration.LootFadePercent = v / 100f, width: 200, format: "%.0f%%",
            hint: "(0% = no fade)");
        ImGui.EndDisabled();

        ImGui.Dummy(new Vector2(0, 4));
        ImGui.BeginDisabled(!actionFadeHandler.IsAvailable);
        ConfigCheckbox(
            "Fade synced down actions##actionfade",
            configuration.ActionFadeEnabled,
            v => { configuration.ActionFadeEnabled = v; actionFadeHandler.SetEnabled(v); },
            actionFadeHandler.IsAvailable
                ? "Fades hotbar actions above your current level, like when synced down in a duty. Cooldowns and resources are left alone."
                : "Unavailable: the hotbar update could not be hooked on your current game version.");

        ImGui.BeginDisabled(!configuration.ActionFadeEnabled);
        ConfigSliderFloat("Fade amount##actionfadeamount", configuration.ActionFadePercent * 100f, 0f, 90f,
            v => configuration.ActionFadePercent = v / 100f, width: 200, format: "%.0f%%",
            hint: "(default 70%)");
        ImGui.EndDisabled();
        ImGui.EndDisabled();

        // ── Hide MP bars ──────────────────────────────────────────────────────
        SubsectionLabel("Hide MP bars",
            "Hides the MP bar for jobs that don't use MP (melee, tanks, ranged physical, etc.).");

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

        // ── Repair ────────────────────────────────────────────────────────────
        SubsectionLabel("Repair",
            "Adds a debuff icon to Status (Other) when your gear durability drops below a threshold. " +
            "Critical takes priority over Low, only one icon appears at a time.");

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
            if (ImGui.Button(testing ? "Stop testing##repairtest" : "Test at 69%##repairtest"))
                repairHandler.TestPct = testing ? null : 69f;
        }
        ImGui.SameLine();
        Ui.DimmedText("Simulates 69% gear condition to preview the debuff icon.");

        // ── Food check ────────────────────────────────────────────────────────
        SubsectionLabel("Food Check Helper",
            "Warns when party members are missing or running low on food. Triggers automatically on ready check and countdown start. " +
            "You can also use '/hf foodcheck' or '/foodcheck' to check on demand.");

        SectionRow();
        using (ButtonStyle())
        {
            if (ImGui.Button("Test food check##foodchecktest"))
                foodCheckHandler?.ForceCheck();
        }
        ImGui.SameLine();

        ConfigSliderInt("Notify when food below (minutes)##foodcheckthreshold",
            configuration.FoodCheckThreshold, 1, 60,
            v => configuration.FoodCheckThreshold = v, width: 150, hint: "(default 15)");

        ImGui.Dummy(new Vector2(0, 4));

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

        RowGap();
        Ui.DimmedText("Duty scope (combine freely, at least one must be ticked):");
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

        // ── Ready check ───────────────────────────────────────────────────────
        SubsectionLabel("Ready Check Helper");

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
            if (ImGui.Button("Test overlay##rctest"))
                readyCheckHandler.Simulate();
        }
        ImGui.SameLine();
        Ui.DimmedText("Simulates a ready check for 1 second");
        ImGui.EndDisabled();

        // ── Raise and cleanse ─────────────────────────────────────────────────
        SubsectionLabel("Raise and cleanse",
            "Highlights party list members who need a raise or a cleanse. A simple take on RezPls.");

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

        RowGap(2);
        Ui.DimmedTextWrapped("Colours");
        SectionRow();
        ConfigColorEdit4("Already raised##raisecolraised", configuration.RaiseColRaised, v => configuration.RaiseColRaised = v);
        ImGui.SameLine(0, 20);
        ConfigColorEdit4("Being raised##raisecolraising", configuration.RaiseColRaising, v => configuration.RaiseColRaising = v);
        ImGui.SameLine(0, 20);
        ConfigColorEdit4("Redundant cast##raisecolredundant", configuration.RaiseColRedundant, v => configuration.RaiseColRedundant = v);
        ImGui.SameLine(0, 20);
        ConfigColorEdit4("Needs cleanse##raisecolcleanse", configuration.RaiseColCleanse, v => configuration.RaiseColCleanse = v);

        RowGap();
        using (ButtonStyle())
        {
            if (ImGui.Button("Set to default##raisecoldefault"))
            {
                configuration.RaiseColRaised    = Configuration.DefaultRaiseColRaised;
                configuration.RaiseColRaising   = Configuration.DefaultRaiseColRaising;
                configuration.RaiseColRedundant = Configuration.DefaultRaiseColRedundant;
                configuration.RaiseColCleanse   = Configuration.DefaultRaiseColCleanse;
                configuration.Save();
            }
        }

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

        // ── Combat hits ───────────────────────────────────────────────────────
        SubsectionLabel("Combat Hits",
            "Adds audio and visual feedback to combat events like critical hits and direct hits, built to be expanded over time. " +
            "The default sounds are heavily inspired by TF2, a game near and dear to my heart.");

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

        DrawPvpKillSettings();

        EndSection(10);
    }

    private void DrawPvpKillSettings()
    {
        // ── PvP multikill ─────────────────────────────────────────────────────
        SubsectionLabel("PvP Kill Announcer",
            "League-style callouts for your kills in PvP, with a sound and big text. Only killing blows count, and streaks reset when you die.");

        ImGui.BeginDisabled(!pvpKillHandler.IsAvailable);
        ConfigCheckbox(
            "Enable kill announcer##pvpkill",
            configuration.PvpKillEnabled,
            v => configuration.PvpKillEnabled = v,
            pvpKillHandler.IsAvailable ? "Only active inside PvP duties." : "Unavailable: the game function could not be hooked.");
        ImGui.EndDisabled();

        ImGui.BeginDisabled(!configuration.PvpKillEnabled);
        ConfigCheckbox(
            "Play sound##pvpkillsound",
            configuration.PvpKillSound,
            v => configuration.PvpKillSound = v);

        ConfigCheckbox(
            "Show text##pvpkilltext",
            configuration.PvpKillShowText,
            v => configuration.PvpKillShowText = v);

        ConfigSliderInt("Streak window (s)##pvpkillwindow", configuration.PvpKillWindowSeconds, 3, 60,
            v => configuration.PvpKillWindowSeconds = v,
            hint: "(default 10)", desc: "How long after a kill the next one still adds to the streak. After a quadra kill, a penta gets at least 30s, like in League.");

        ConfigSliderFloat("Volume##pvpkillvol", configuration.PvpKillVolume * 100f, 0f, 100f,
            v => configuration.PvpKillVolume = v / 100f, format: "%.0f%%");

        ConfigSliderFloat("Text size##pvpkillscale", configuration.PvpKillTextScale, 0.5f, 2f,
            v => configuration.PvpKillTextScale = v, format: "%.2fx");

        ConfigSliderFloat("Text height##pvpkillheight", configuration.PvpKillTextHeight * 100f, 5f, 90f,
            v => configuration.PvpKillTextHeight = v / 100f, format: "%.0f%% from top");

        RowGap();
        using (ButtonStyle())
        {
            if (ImGui.Button("Reset text to default##pvpkilltextreset"))
            {
                configuration.PvpKillTextScale  = Configuration.DefaultPvpKillTextScale;
                configuration.PvpKillTextHeight = Configuration.DefaultPvpKillTextHeight;
                configuration.Save();
            }
        }

        DrawPvpKillCallouts("Multikills", PvpKillHandler.Multikills);
        DrawPvpKillCallouts("Killing sprees", PvpKillHandler.Sprees);
        DrawPvpKillCallouts("Other", PvpKillHandler.Others);
        ImGui.EndDisabled();
    }

    // Name and a short "how to get it" line per callout id; {0} is the streak window in seconds
    private static readonly Dictionary<string, (string Name, string Desc)> PvpKillCalloutInfo = new()
    {
        ["kill"]          = ("Kill",          "A kill that earns nothing else"),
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

    // One group of callouts: a header, then each callout as a toggle with its trigger underneath,
    // and a full-size Test button to the right, centred on the two lines
    private void DrawPvpKillCallouts(string header, PvpKillHandler.Callout[] callouts)
    {
        RowGap(6);
        Ui.DimmedText(header);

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
                if (ImGui.Button($"Test##pvpkilltest{c.Id}")) pvpKillHandler.Test(c);
            }
        }
    }

    // Dims unticked districts so it's clear which ones auto-sweep-all will visit.
    private void DrawWardInfoAutoSweepCheckbox(string label, bool current, Action<bool> setter)
    {
        using (ImRaii.PushColor(ImGuiCol.Text, Theme.ColWhiteDim, !current))
            ConfigCheckbox(label, current, setter);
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

        Ui.DimmedTextWrapped(label);

        ImGui.SameLine();
        using (ButtonStyle())
        {
            if (ImGui.Button($"Test##{id}test"))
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

        RowGap(2);
        using (ButtonStyle())
        {
            if (ImGui.Button($"Reset to default##{id}rst")) setSound("");
        }
        ImGui.SameLine();
        using (ButtonStyle())
        {
            if (ImGui.Button($"Browse...##{id}brw"))
                fileDialogManager.OpenFileDialog(
                    "Select sound file",
                    SoundEngine.FileFilter,
                    (ok, p) => { if (ok) setSound(p); });
        }
        ImGui.SameLine();
        Ui.DimmedText(string.IsNullOrEmpty(sound) ? "Default sound" : $"Current: {Path.GetFileName(sound)}");

        SectionRow();
        ImGui.SetNextItemWidth(160);
        var v = vol * 100f;
        using (InputStyle())
        {
            // Slider drags 0-100%; no AlwaysClamp so Ctrl+Click can type up to 300%, capped by the setter.
            if (ImGui.SliderFloat($"##{id}vol", ref v, 0f, 100f, "%.0f%%")) setVol(Math.Clamp(v, 0f, 300f) / 100f);
            if (ImGui.IsItemDeactivatedAfterEdit()) configuration.Save();
        }

        ImGui.EndDisabled();

        ImGui.EndGroup();
        Anchor(id, $"Combat hit: {label}", "Audio/visual feedback settings for this hit type");
    }
}
