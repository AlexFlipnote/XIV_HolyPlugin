namespace HoliestFluffiness.Windows;

public enum ConfigSection
{
    Client     = 0,
    Login      = 1,
    Indicators = 2, // shown as HUD
    // 3 unused; values stay stable for saved LastSelectedSection
    Database   = 4,
    Characters = 5,
    Bids       = 6,
    About      = 7,
    Social     = 8,
    Aliases    = 12,
    Housing    = 13,
    Performance = 14,
    Combat     = 15,
    // 9 unused (Inventory merged into Characters), 10 unused (Ward Info settings are in Housing),
    // 11 unused (Addresses got its own window); same reason
}
