namespace HoliestFluffiness;

// Fixed game facts used by more than one feature
internal static class GameConstants
{
    // Entity id the game uses for "no object" (empty party slot, no owner, no killer)
    internal const uint InvalidEntityId = 0xE0000000;

    // Party HUD slots, and HUD raid member slots (alliance and 48-man, 8 per group)
    internal const int PartySize       = 8;
    internal const int RaidMemberSlots = 40;

    // Wards in each residential district, per world
    internal const int WardsPerDistrict = 30;

    // Character select slots per world, as used by /hchr <world> <slot>
    internal const int MaxCharacterSlots = 8;

    // Default client window title, restored when the custom title is empty
    internal const string DefaultWindowTitle = "FINAL FANTASY XIV";
}
