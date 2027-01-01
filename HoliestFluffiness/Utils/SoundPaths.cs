namespace HoliestFluffiness;

// Bundled default sounds, relative to the plugin folder. Resolve to a full path with SoundEngine.Bundled.
internal static class SoundPaths
{
    internal const string CombatCritical       = "Sounds/Combat/critical.wav";
    internal const string CombatDirectCritical = "Sounds/Combat/direct_critical.wav";
    internal const string CombatHeal           = "Sounds/Combat/heal.mp3";

    internal const string CommendOneThird    = "Sounds/Congratulations/one-third.mp3";
    internal const string CommendTwoThirds   = "Sounds/Congratulations/two-thirds.mp3";
    internal const string CommendThreeThirds = "Sounds/Congratulations/three-thirds.mp3";
    internal const string CommendAllSeven    = "Sounds/Congratulations/all-seven.mp3";

    internal const string DoorbellEnter = "Sounds/Doorbell/doorbell.mp3";
    internal const string DoorbellLeave = "Sounds/Doorbell/leave.mp3";

    internal const string FoodCheck      = "Sounds/FoodCheck/hungry.mp3";
    internal const string LotteryBid     = "Sounds/Lottery/cash-register.mp3";
    // One step per pat, lowest first. Spray sounds from Jet Set Radio by SEGA
    internal static readonly string[] PatCombo =
    [
        "Sounds/Pats/combo_1.ogg", "Sounds/Pats/combo_2.ogg", "Sounds/Pats/combo_3.ogg",
        "Sounds/Pats/combo_4.ogg", "Sounds/Pats/combo_5.ogg", "Sounds/Pats/combo_6.ogg",
    ];
    internal const string PatComboEnd = "Sounds/Pats/combo_end.ogg";

    internal const string Targeted       = "Sounds/Targeting/looking.mp3";
    internal const string ApartmentFound = "Sounds/WardInfo/tada.mp3";
    // Same fanfare as a found apartment, on purpose
    internal const string LotteryWon     = ApartmentFound;
}
