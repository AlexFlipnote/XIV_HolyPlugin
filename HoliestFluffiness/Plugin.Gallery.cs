using System;
using System.Collections.Generic;
using System.Linq;
using Dalamud.Interface.Windowing;
using HoliestFluffiness.Handlers;
using HoliestFluffiness.Windows;

namespace HoliestFluffiness;

// The list behind the UI tab in /hdebug. The names in here are made up, don't let real characters slip in.
public sealed partial class Plugin
{
    private sealed record GalleryParts(
        LoginInfoWindow LoginInfo, FpsChartWindow Fps, AliasEditWindow AliasEdit, LotterySaleWindow Lottery,
        EstateQuickAddWindow Estate, ApartmentSweepWindow Sweep, HouseReminderWindow HouseReminder, PreviewBulkRun BulkRun,
        RaiseCleanseOverlay RaiseCleanse, PvpKillHandler PvpKill, PatHandler Pats);

    private List<GalleryEntry> BuildGallery(GalleryParts p)
    {
        var c = configuration;
        return
        [
            Win("Settings", "/hf", configWindow),
            Win("Nearby", "/nearby", nearbyWindow),
            Win("FATEs", "/fates", fateListWindow),
            Win("Ping chart", "Clicking the ping in the server info bar", pingChartWindow),
            Win("FPS chart", "Clicking the FPS in the server info bar", p.Fps),
            Win("Pats", "/pats", patWindow),
            Win("Notes", "/notes", notesWindow),
            Win("Addresses", "/ht", addressWindow),
            Win("Character folder", "/hchr", characterFolderWindow),
            Win("Media", "/media", mediaWindow),
            Win("Commands", "/hhelp", commandListWindow),
            new("Window", "Ward info", "/wardinfo, or next to the ward list", wardInfoWindow.ShowStandalone,
                () => wardInfoWindow.IsOpen, () => wardInfoWindow.IsOpen = false, Needs: () => c.WardInfoWindowEnabled ? null : "ward info"),
            new("Window", "New alias", "Adding an alias in the settings", () => p.AliasEdit.Show(null), () => p.AliasEdit.IsOpen, () => p.AliasEdit.IsOpen = false),
            new("Window", "New address", "Adding an address", () => addressWindow.ShowNew("Mist", 17, 45), () => addressWindow.IsOpen, () => addressWindow.IsOpen = false, Target: addressWindow),

            Popup("Character info", "After logging in", p.LoginInfo, () => p.LoginInfo.SetData("Fluffy Example @ Phantom", "Holy Samples <<Fluff>>",
                "Just here for the pats", "Mist, Ward 17, Plot 45", "The Goblet, Ward 3, Plot 12", [0, 1, 2, 3, 4])),
            Popup("Character info, switching", "While changing character", p.LoginInfo, () =>
            {
                p.LoginInfo.SetChangingState("Fluffy Example", "Phantom");
                p.LoginInfo.IsOpen = true;
            }),
            Popup("No-kill", "When a lobby error was caught", noKillWindow, () => noKillWindow.Show(3, "Fluffy Example", "Phantom",
                [DateTime.Now.AddMinutes(-42), DateTime.Now.AddMinutes(-7), DateTime.Now])),
            Popup("Character picker", "On the title screen", charPickerWindow, () => charPickerWindow.Show(SampleCharacters(), isPreview: true)),
            Popup("Note, one page", "Popping out a note, or entering its duty", notePreviewWindow, () => notePreviewWindow.Show(SampleNotes(1))),
            Popup("Notes, more pages", "A duty with several notes", notePreviewWindow, () => notePreviewWindow.Show(SampleNotes(3))),

            Sample("House reminder", "Houses close to demolition", p.HouseReminder, () => p.HouseReminder.Preview(SampleRisks(3)), () => p.HouseReminder.IsPreview, () => p.HouseReminder.Preview(null)),
            Sample("House reminder, long list", "More houses than fit", p.HouseReminder, () => p.HouseReminder.Preview(SampleRisks(12)), () => p.HouseReminder.IsPreview, () => p.HouseReminder.Preview(null)),
            Sample("House reminder, all safe", "Nothing at risk", p.HouseReminder, () => p.HouseReminder.Preview([]), () => p.HouseReminder.IsPreview, () => p.HouseReminder.Preview(null)),

            Sweep(p.Sweep, "Apartment sweep, running", "While looking for an apartment", new SweepProgress("Shirogane", 12, true, "Checking the building...", 2, 23), null),
            Sweep(p.Sweep, "Apartment sweep, found", "A free room turned up", null, new(ApartmentSweepOutcome.Found, "Shirogane", SampleVacancies, 31, null), canContinue: true),
            Sweep(p.Sweep, "Apartment sweep, all full", "Every building is full", null, new(ApartmentSweepOutcome.Exhausted, "Shirogane", [], 60, null)),
            Sweep(p.Sweep, "Apartment sweep, finished", "Done, with rooms found", null, new(ApartmentSweepOutcome.Exhausted, "Shirogane", SampleVacancies, 60, null)),
            Sweep(p.Sweep, "Apartment sweep, stopped", "Something went wrong", null,
                new(ApartmentSweepOutcome.Failed, "Shirogane", SampleVacancies, 14, "Could not reach the apartment entrance in time. Try again from the ward's aetheryte."), canContinue: true),

            Sample("Lottery", "Next to a lottery placard", p.Lottery, () => p.Lottery.Preview(entered: false), () => p.Lottery.IsPreview, p.Lottery.EndPreview),
            Sample("Lottery, entered", "Same, after bidding on it", p.Lottery, () => p.Lottery.Preview(entered: true), () => p.Lottery.IsPreview, p.Lottery.EndPreview),
            Sample("Add to addresses", "On top of a house placard", p.Estate, () => p.Estate.Preview(isSaved: false), () => p.Estate.IsPreview, p.Estate.EndPreview),
            Sample("Add to addresses, saved", "Same, for a saved address", p.Estate, () => p.Estate.Preview(isSaved: true), () => p.Estate.IsPreview, p.Estate.EndPreview),

            Sample("Bulk run, progress", "During house bids or the updater", p.BulkRun, p.BulkRun.ShowProgress, () => p.BulkRun.IsShown, p.BulkRun.Close),
            Sample("Bulk run, problem", "Paused on something it can't do", p.BulkRun, p.BulkRun.ShowProblem, () => p.BulkRun.IsShown, p.BulkRun.Close),
            Sample("Bulk run, summary", "When a run is done", p.BulkRun, p.BulkRun.ShowSummary, () => p.BulkRun.IsShown, p.BulkRun.Close),

            .. Enum.GetValues<RaiseCleanseState>().Select((state, i) => new GalleryEntry("Overlay", $"Raise and cleanse: {RaiseCleanseOverlay.StateNames[i]}", "On the party list",
                () => (p.RaiseCleanse.DebugEnabled, p.RaiseCleanse.DebugState) = (true, state),
                () => p.RaiseCleanse.DebugEnabled && p.RaiseCleanse.DebugState == state,
                () => p.RaiseCleanse.DebugEnabled = false, IsSample: true)),
            Flash("Ready check", "On the party list after a ready check", readyCheckHandler.Simulate, () => c.ReadyCheckDrawOverlay, "the ready check overlay"),
            Flash("Food check", "On whoever is out of food", foodCheckHandler.ForceCheck, () => c.FoodCheckHighlight, "the food check highlight"),
            Flash("Pat combo", "Getting a lot of pats", p.Pats.TestCombo, () => c.PatComboShow, "the pat combo text"),
            Flash("Pat combo, given", "Giving a lot of pats", p.Pats.TestGiven, () => c.PatGivenShow, "the combo for pats you give"),
            Flash("Pat milestone", "Every 25 pats", p.Pats.TestSplash, () => c.PatMilestoneText, "the pat milestone text"),

            .. PvpKillHandler.Multikills.Concat(PvpKillHandler.Sprees).Concat(PvpKillHandler.Others).Select(callout => Flash($"PvP: {callout.Text}", "PvP kills",
                () => p.PvpKill.Test(callout), () => c.PvpKillShowText, "the PvP kill text")),

            new("Toast", "Short", "Most things that were copied or saved", () => Toasts.Show("Lottery", "Sale copied to clipboard.")),
            new("Toast", "Title only", "Rarely", () => Toasts.Show("Just a title")),
            new("Toast", "Long", "When there is more to say", () => Toasts.Show("Apartment sweep",
                "Found three buildings with free rooms in Shirogane, the first one is room 42 in ward 12 (subdivision).")),
        ];
    }

    private static GalleryEntry Win(string name, string when, Window window) =>
        new("Window", name, when, () => window.IsOpen = true, () => window.IsOpen, () => window.IsOpen = false, Target: window);

    private static GalleryEntry Popup(string name, string when, Window window, Action open) =>
        new("Popup", name, when, open, () => window.IsOpen, () => window.IsOpen = false, Target: window);

    private static GalleryEntry Sample(string name, string when, object target, Action open, Func<bool> isOpen, Action close) =>
        new("Popup", name, when, open, isOpen, close, IsSample: true, Target: target);

    private static GalleryEntry Sweep(ApartmentSweepWindow window, string name, string when, SweepProgress? progress,
        ApartmentSweepResult? result, bool canContinue = false) =>
        Sample(name, when, window, () => window.Preview(progress, result, canContinue), () => window.IsPreviewing(progress, result), window.EndPreview);

    private static GalleryEntry Flash(string name, string when, Action play, Func<bool> isOn, string setting) =>
        new("Overlay", name, when, play, Needs: () => isOn() ? null : setting);

    private static List<CharacterRecord> SampleCharacters() =>
    [
        .. new[] { "Fluffy Example", "Holy Sample", "Test Person", "Made Up", "Nobody Atall" }.Select((name, i) => new CharacterRecord
        {
            Key = $"{name}@Phantom", Name = name, World = i < 3 ? "Phantom" : "Louisoix", Slot = i % 3 + 1, LastSeen = DateTime.UtcNow.AddDays(-i * 9),
        }),
    ];

    private static List<NoteRecord> SampleNotes(int count) =>
    [
        .. Enumerable.Range(1, count).Select(i => new NoteRecord
        {
            // Negative, so editing a real note can't land in here
            Id = -i, DutyId = -1, Title = $"Sample note {i}",
            Content = "Tanks north, healers south.\n\nStack for the first hit, spread for the second, and please remember to eat something before the pull.",
        }),
    ];

    private static List<HouseRisk> SampleRisks(int count)
    {
        double?[] left = [-2, 1.5, 6, null];
        string[] houses = ["Mist, Ward 17, Plot 45", "The Goblet, Ward 3, Plot 12", "Shirogane, Ward 21, Plot 8"];
        return [.. Enumerable.Range(0, count).Select(i => new HouseRisk(
            new CharacterRecord { Key = $"sample{i}", Name = $"Fluffy Example {i + 1}", World = "Phantom" }, houses[i % houses.Length],
            left[i % left.Length] is { } days ? DateTime.UtcNow.AddDays(days - HouseReminderHandler.DemolitionDays) : null,
            left[i % left.Length] ?? 0))];
    }

    private static readonly ApartmentVacancy[] SampleVacancies = [new(4, false, 17, 1), new(12, true, 42, 6)];
}
