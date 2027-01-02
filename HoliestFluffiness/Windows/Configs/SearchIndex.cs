using System.Collections.Generic;

namespace HoliestFluffiness.Windows;

// Ordered so search results can group by kind: sections first, then their groups, then settings.
public enum SearchEntryKind
{
    Section    = 0,
    Subsection = 1,
    Setting    = 2,
}

public readonly record struct SettingEntry(
    string Title,
    string? Desc,
    ConfigSection Section,
    string Key,
    SearchEntryKind Kind = SearchEntryKind.Setting,
    string? Keywords = null);

public partial class ConfigWindow
{
    // Populated at draw time by Anchor(), so every call site is the source of truth for its own
    // entry. A section only lands here once it has been drawn at least once this session.
    private static class SearchIndex
    {
        // Sentinel key for a whole-section entry; clicking one just opens the section.
        public const string SectionKey = "__section";

        // Prefix that keeps subsection entries out of the setting key space
        public const string SubsectionKeyPrefix = "__sub_";

        private static readonly Dictionary<(ConfigSection Section, string Key), SettingEntry> Registry = new();

        public static IEnumerable<SettingEntry> Entries => Registry.Values;

        // Bumped on every registration so callers can cheaply detect a changed registry
        public static int Version { get; private set; }

        // The enum name is not always what the user sees
        public static string DisplayName(ConfigSection section) => section switch
        {
            ConfigSection.Client     => "Client",
            ConfigSection.Performance => "Performance",
            ConfigSection.Combat     => "Combat",
            ConfigSection.Login      => "Login",
            ConfigSection.Indicators => "HUD",
            ConfigSection.Social     => "Social",
            ConfigSection.Housing    => "Housing",
            ConfigSection.Database   => "Database",
            ConfigSection.Characters => "Characters",
            ConfigSection.Bids       => "House bids",
            ConfigSection.Aliases    => "Aliases",
            ConfigSection.About      => "About",
            _                        => section.ToString(),
        };

        // Characters/Bids/Aliases/About are never drawn by the search warm-up pass, so seeding them up front
        // is the only way they are findable before first opening them.
        static SearchIndex()
        {
            Seed(ConfigSection.Client, "Settings that change client/application behaviour.",
                "window title taskbar flash anti-afk mouse media music spotify song aliases notes");
            Seed(ConfigSection.Performance, "Frame rate, rendering and ping.",
                "physics fps limit cap frame rate unfocused background ping server bar rendering gpu fade");
            Seed(ConfigSection.Combat, "Party helpers, gear and food reminders, and hit feedback.",
                "repair food check ready check raise cleanse combat hits pvp kill sound");
            Seed(ConfigSection.Login, "The title screen, the login queue, and what happens when you log in with a character.",
                "welcome message fashion accessory glamour idle movie congestion queue no-kill lobby error");
            Seed(ConfigSection.Indicators, "In-game indicators and changes to the game's own UI.",
                "indicators loot mp bar cast bar hotbar location server bar");
            Seed(ConfigSection.Social, "Nearby players, targeting tracker, pats and hugs, commendation sounds, and nameplate tweaks.",
                "minimap map dots friends nameplate commendation pat pet hug dote emote combo counter targeting server bar");
            Seed(ConfigSection.Housing, "Saved addresses, ward info, lottery bids, the demolition reminder and the house doorbell.",
                "house plot ward district apartment ht wardinfo travel teleport lifestream address lottery bid placard demolition reminder inactive doorbell");
            Seed(ConfigSection.Database, "Tracks info for your own characters only, across every world and data center you play on. " +
                "Everything is stored in a local SQLite database on your machine, nothing is ever sent anywhere.",
                "sqlite storage backup export chrdir hchr folder copy import keybinds hud hotbar");
            Seed(ConfigSection.Characters, "Cached info for every character you've logged into, including gil, MGP, houses, and tracked items.",
                "gil mgp inventory houses submarine alt");
            Seed(ConfigSection.Bids, "Housing lottery bids tracked automatically when you place or confirm a bid.",
                "housing lottery plot ward collect results refund won chain bids paste");
            Seed(ConfigSection.Aliases, "Your own commands that run one or more others.",
                "alias command macro shortcut custom slash wait");
            Seed(ConfigSection.About, "Plugin info and appearance options.",
                "version theme colour color opacity");
        }

        private static void Seed(ConfigSection section, string desc, string keywords) =>
            Register(section, SectionKey, DisplayName(section), desc, SearchEntryKind.Section, keywords);

        public static void Register(ConfigSection section, string key, string title, string? desc,
            SearchEntryKind kind = SearchEntryKind.Setting, string? keywords = null)
        {
            Registry[(section, key)] = new SettingEntry(title, desc, section, key, kind, keywords);
            Version++;
        }
    }
}
