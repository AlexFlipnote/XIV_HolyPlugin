using System;
using System.Numerics;
using Dalamud.Bindings.ImGui;
using Dalamud.Interface;
using Dalamud.Interface.Utility.Raii;
using HoliestFluffiness.Handlers;

namespace HoliestFluffiness.Windows;

public partial class ConfigWindow
{
    // Previews a doorbell event (0=enter, 1=already-here, 2=leave); wired to Plugin.TestDoorbell.
    private readonly Action<int>? onTestDoorbell;

    private readonly HouseReminderHandler houseReminderHandler;

    private void DrawHousingSection()
    {
        BeginSection("Housing", "Saved addresses, ward info, lottery bids, the demolition reminder and the house doorbell.", filter: true);

        if (BeginFeature("Addresses##addressesenabled", configuration.AddressesEnabled, v => configuration.AddressesEnabled = v,
                "Save housing plots under a name and teleport there through Lifestream. Open the list with /ht, or go straight " +
                "to one with /ht NAME (partial names work)."))
        {
            ImGui.BeginDisabled(!configuration.AddressesEnabled);
            ConfigCheckbox(
                "Show quick-add in estate info##addressquickadd",
                configuration.AddressQuickAddEnabled,
                v => configuration.AddressQuickAddEnabled = v,
                "Puts an \"Add to addresses\" button above the estate placard (any plot, owned or for sale). " +
                "It opens the window with the district, ward and plot already filled in.");
            ImGui.EndDisabled();
            EndFeature();
        }

        if (BeginFeature("Ward info##wardinfoenabled", configuration.WardInfoWindowEnabled, v => configuration.WardInfoWindowEnabled = v,
                "Docks a searchable, sortable plot table (owner/FC, price, availability) to the right of the " +
                "\"Select Residential Ward\" menu, and enables the /wardinfo (alias /wi) command that opens it " +
                "as its own standalone window. Also docks a lottery panel (entries, odds, \"Copy sale\") next to " +
                "\"For Sale\" placards that are selling via lottery. Session-only: never written to disk."))
        {
            ImGui.BeginDisabled(!configuration.WardInfoWindowEnabled);
            ConfigCheckbox(
                "Auto-copy lottery sales##lotteryautocopy",
                configuration.LotteryAutoCopy,
                v => configuration.LotteryAutoCopy = v,
                "Copies the sale to your clipboard as soon as a lottery \"For Sale\" placard opens, same as " +
                "pressing \"Copy sale\". Overwrites whatever was on the clipboard.");
            ConfigCheckbox(
                "Open placard of empty plots##wardinfoopenplacard",
                configuration.WardInfoOpenPlacard,
                v => configuration.WardInfoOpenPlacard = v,
                "When you click an unowned plot in the /wardinfo window, walks to its placard once Lifestream " +
                "arrives and opens the preview (does not bid for you).");

            NestedLabel("Auto districts to check");
            ImGui.Indent(NestedIndent);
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
            ImGui.Unindent(NestedIndent);

            NestedLabel("Apartment sound");
            ImGui.Indent(NestedIndent);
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
            ImGui.Unindent(NestedIndent);
            ImGui.EndDisabled();
            EndFeature();
        }

        // Locked while collecting, or the page showing its progress would vanish
        if (BeginFeature("House bids##bidsenabled", configuration.BidsEnabled && configuration.CharactersDbEnabled,
                v => configuration.BidsEnabled = v,
                "Adds a House bids tab that keeps track of your housing lottery bids. " +
                "Turning it off stops new bids from being tracked, the ones already listed are kept." + NeedsDatabase,
                configuration.CharactersDbEnabled && !lotteryRun.IsRunning))
        {
            ImGui.BeginDisabled(!configuration.CharactersDbEnabled);
            ImGui.BeginDisabled(!configuration.BidsEnabled);
            DrawBidSounds();
            ImGui.EndDisabled();
            ImGui.EndDisabled();
            EndFeature();
        }

        if (BeginFeature("Private house reminder##housereminder", configuration.HouseReminderEnabled && configuration.CharactersDbEnabled,
                v => configuration.HouseReminderEnabled = v,
                $"Warns on game start when a private house nears the {HouseReminderHandler.DemolitionDays} day " +
                "auto-demolition, with a button to go home. Also /hf house." + NeedsDatabase,
                configuration.CharactersDbEnabled))
        {
            ImGui.BeginDisabled(!configuration.CharactersDbEnabled);
            ImGui.BeginDisabled(!configuration.HouseReminderEnabled);
            ConfigInputInt("Days of warning##housereminderdays", configuration.HouseReminderDays, 1,
                HouseReminderHandler.DemolitionDays - 1, v => configuration.HouseReminderDays = v, width: 90,
                desc: "How many days before demolition a house shows up in the reminder");
            ImGui.SameLine();
            using (ButtonStyle())
            {
                if (Widgets.Button(FontAwesomeIcon.Home, "Show reminder##housereminderopen"))
                    houseReminderHandler.Show();
            }
            ImGui.EndDisabled();
            ImGui.EndDisabled();
            EndFeature();
        }

        if (BeginFeatureGroup("House doorbell", "Alerts when players enter or leave a house, or are already present when you arrive.",
                configuration.DoorbellEnterChat || configuration.DoorbellEnterSound,
                configuration.DoorbellAlreadyHereChat || configuration.DoorbellAlreadyHereSound,
                configuration.DoorbellLeaveChat || configuration.DoorbellLeaveSound))
        {
            DrawDoorbellBlock(
                "doorbellenter", "Someone entered", SoundEngine.Bundled(SoundPaths.DoorbellEnter), () => onTestDoorbell?.Invoke(0),
                configuration.DoorbellEnterChat,    v => configuration.DoorbellEnterChat = v,
                configuration.DoorbellEnterText,    v => configuration.DoorbellEnterText = v, Configuration.DefaultDoorbellEnterText,
                configuration.DoorbellEnterSound,   v => configuration.DoorbellEnterSound = v,
                configuration.DoorbellEnterSoundPath,   p => { configuration.DoorbellEnterSoundPath   = p; configuration.Save(); },
                configuration.DoorbellEnterSoundVolume, v => configuration.DoorbellEnterSoundVolume = v,
                firstSet: true);

            DrawDoorbellBlock(
                "doorbellalready", "Already inside when you arrive", SoundEngine.Bundled(SoundPaths.DoorbellEnter), () => onTestDoorbell?.Invoke(1),
                configuration.DoorbellAlreadyHereChat,    v => configuration.DoorbellAlreadyHereChat = v,
                configuration.DoorbellAlreadyHereText,    v => configuration.DoorbellAlreadyHereText = v, Configuration.DefaultDoorbellAlreadyHereText,
                configuration.DoorbellAlreadyHereSound,   v => configuration.DoorbellAlreadyHereSound = v,
                configuration.DoorbellAlreadyHereSoundPath,   p => { configuration.DoorbellAlreadyHereSoundPath   = p; configuration.Save(); },
                configuration.DoorbellAlreadyHereSoundVolume, v => configuration.DoorbellAlreadyHereSoundVolume = v);

            DrawDoorbellBlock(
                "doorbellleave", "Someone left", SoundEngine.Bundled(SoundPaths.DoorbellLeave), () => onTestDoorbell?.Invoke(2),
                configuration.DoorbellLeaveChat,    v => configuration.DoorbellLeaveChat = v,
                configuration.DoorbellLeaveText,    v => configuration.DoorbellLeaveText = v, Configuration.DefaultDoorbellLeaveText,
                configuration.DoorbellLeaveSound,   v => configuration.DoorbellLeaveSound = v,
                configuration.DoorbellLeaveSoundPath,   p => { configuration.DoorbellLeaveSoundPath   = p; configuration.Save(); },
                configuration.DoorbellLeaveSoundVolume, v => configuration.DoorbellLeaveSoundVolume = v);
            EndFeature();
        }

        EndSection(10);
    }

    private string NeedsDatabase => configuration.CharactersDbEnabled ? "" : " Needs the character database, turn that on in Database first.";

    private void DrawBidSounds()
    {
        NestedLabel("Bid sounds");
        ImGui.Indent(NestedIndent);
        ConfigCheckbox(
            "Play sound when a lottery bid is placed##lotterybidsound",
            configuration.LotteryBidSound,
            v => configuration.LotteryBidSound = v,
            "Plays a sound when the game confirms your lottery entry for a plot.");

        ImGui.BeginDisabled(!configuration.LotteryBidSound);
        ImGui.Dummy(new Vector2(0, 2));
        DrawSoundPicker(
            "lotterybid", "Lottery bid sound",
            SoundEngine.Bundled(SoundPaths.LotteryBid),
            configuration.LotteryBidSoundPath,
            configuration.LotteryBidSoundVolume,
            p => { configuration.LotteryBidSoundPath = p; configuration.Save(); },
            v => configuration.LotteryBidSoundVolume = v);
        ImGui.EndDisabled();

        ImGui.Dummy(new Vector2(0, 10));
        ConfigCheckbox(
            "Play sound when Collect results finds a won lottery##lotterywinsound",
            configuration.LotteryWinSound,
            v => configuration.LotteryWinSound = v,
            "Plays a sound when the Collect results button in House bids opens a placard you won. " +
            "The taskbar flashes either way.");

        ImGui.BeginDisabled(!configuration.LotteryWinSound);
        ImGui.Dummy(new Vector2(0, 2));
        DrawSoundPicker(
            "lotterywin", "Lottery win sound",
            SoundEngine.Bundled(SoundPaths.LotteryWon),
            configuration.LotteryWinSoundPath,
            configuration.LotteryWinSoundVolume,
            p => { configuration.LotteryWinSoundPath = p; configuration.Save(); },
            v => configuration.LotteryWinSoundVolume = v);
        ImGui.EndDisabled();
        ImGui.Unindent(NestedIndent);
    }

    private void DrawWardInfoAutoSweepCheckbox(string label, bool current, Action<bool> setter)
    {
        using (ImRaii.PushColor(ImGuiCol.Text, Theme.ColWhiteDim, !current))
            ConfigCheckbox(label, current, setter);
    }

    // One doorbell event: Test button, optional chat line ("<player>" token) and optional sound. Mirrors DrawCombatBlock.
    private void DrawDoorbellBlock(
        string id, string label, string defaultSoundPath, Action onTest,
        bool chat,        Action<bool>   setChat,
        string text,      Action<string> setText, string defaultText,
        bool sound,       Action<bool>   setSound,
        string soundPath, Action<string> setSoundPath,
        float volume,     Action<float>  setVolume,
        bool firstSet = false)
    {
        ImGui.BeginGroup();

        if (firstSet) SectionRow();
        else RowGap(6);

        DimWrapped(label);

        ImGui.SameLine();
        using (ButtonStyle())
        {
            if (Widgets.Button(FontAwesomeIcon.Play, $"Test##{id}test")) onTest();
        }

        // Row 1: [x] Print in chat  [message]  [Reset]  <player> = name
        using (CheckboxStyle())
        {
            var c = chat;
            SectionRow();
            if (ImGui.Checkbox($"Print in chat##{id}chat", ref c)) { setChat(c); configuration.Save(); }
        }
        ImGui.SameLine(0, 8);
        ImGui.BeginDisabled(!chat);
        ImGui.SetNextItemWidth(220);
        var t = text;
        using (InputStyle())
        {
            if (ImGui.InputText($"##{id}txt", ref t, 128)) setText(t);
            if (ImGui.IsItemDeactivatedAfterEdit()) configuration.Save();
        }
        ImGui.SameLine();
        using (ButtonStyle())
        {
            if (Widgets.Button(FontAwesomeIcon.Undo, $"Reset##{id}txtrst")) { setText(defaultText); configuration.Save(); }
        }
        ImGui.SameLine();
        Ui.DimmedText("<player> = name");
        ImGui.EndDisabled();

        // Row 2: [x] Play a sound
        SectionRow();
        using (CheckboxStyle())
        {
            var s = sound;
            if (ImGui.Checkbox($"Play a sound##{id}en", ref s)) { setSound(s); configuration.Save(); }
        }

        // Sound file + volume (dimmed when disabled). No per-picker test; the Test button above covers it.
        ImGui.BeginDisabled(!sound);
        ImGui.Dummy(new Vector2(0, 2));
        DrawSoundPicker(id, $"Doorbell: {label}", defaultSoundPath, soundPath, volume, setSoundPath, setVolume, showTest: false);
        ImGui.EndDisabled();

        ImGui.EndGroup();
        Anchor(id, $"Doorbell: {label}", "Doorbell chat text and sound settings");
    }
}
