using Rx = System.Text.RegularExpressions.Regex;

namespace HoliestFluffiness;

// Turns the free-form destination a /hw command passes on to Lifestream into a readable label
internal static class LifestreamDestination
{
    // Friendly label for the swap toast, or null when there is no follow-up destination
    internal static string? Describe(string? raw)
    {
        var d = raw?.Trim();
        if (string.IsNullOrEmpty(d)) return null;

        var lower = d.ToLowerInvariant();
        var head  = lower.Split(' ', 2)[0];
        return lower switch
        {
            "fc" or "free" or "company" or "free company" => "Free Company estate",
            "home" or "house" or "private"                => "Private estate",
            "apt" or "apartment"                          => "Apartment",
            "ws" or "workshop"                            => "FC workshop",
            "shared"                                      => "Shared estate",
            "auto"                                        => "Estate",
            "mb" or "market"                              => "Market board",
            _ when head is "gc" or "gcc" or "hc" or "hcc" or "fcgc" or "gcfc" => "Grand Company",
            _ when head is "inn" or "hinn"                => "Inn",
            _ when head is "island" or "is" or "sanctuary" => "Island Sanctuary",
            _                                             => FormatHousingAddress(d) ?? d,
        };
    }

    // District, ward and plot of a plain plot address ("lavender 11 15"), or null for anything else
    // (apartments, subdivision-only, aliases like "fc")
    internal static (string District, int Ward, int Plot)? ParsePlot(string? raw)
    {
        if (string.IsNullOrWhiteSpace(raw)) return null;
        var m = Rx.Match(FormatHousingAddress(raw) ?? "", @"^(.+), Ward (\d+), Plot (\d+)");
        return m.Success ? (m.Groups[1].Value, int.Parse(m.Groups[2].Value), int.Parse(m.Groups[3].Value)) : null;
    }

    private static readonly (string Alias, string Name)[] DistrictAliases =
    {
        ("the lavender beds", "The Lavender Beds"),
        ("lavender beds",     "The Lavender Beds"),
        ("lavender",          "The Lavender Beds"),
        ("lb",                "The Lavender Beds"),
        ("the goblet",        "The Goblet"),
        ("goblet",            "The Goblet"),
        ("empyreum",          "Empyreum"),
        ("empy",              "Empyreum"),
        ("shirogane",         "Shirogane"),
        ("shiro",             "Shirogane"),
        ("mist",              "Mist"),
    };

    // "mist 5 30" or "Ragnarok, Shirogane, ward 7, plot 30" become "Shirogane, Ward 7, Plot 30".
    // Null when the string is not a recognisable housing address.
    private static string? FormatHousingAddress(string raw)
    {
        var s = Rx.Replace(raw.ToLowerInvariant(), @"[,\.\(\)\t]", " ");
        s = " " + Rx.Replace(s, @"\s+", " ").Trim() + " ";

        string? district = null;
        foreach (var (alias, name) in DistrictAliases)
        {
            if (s.Contains($" {alias} "))
            {
                district = name;
                s = s.Replace($" {alias} ", " ");
                break;
            }
        }
        if (district == null) return null;

        bool isApartment = Rx.IsMatch(s, @"\b(?:apartment|apt)\b") || Rx.IsMatch(s, @"\ba\s*\d");
        bool isSub       = Rx.IsMatch(s, @"\b(?:subdivision|sub)\b");

        int? ward = MatchNum(s, @"\b(?:ward|w)\s*(\d{1,2})\b");
        int? unit = isApartment
            ? MatchNum(s, @"\b(?:apartment|apt|a)\s*(\d{1,3})\b")
            : MatchNum(s, @"\b(?:plot|p)\s*(\d{1,2})\b");

        // Keyword-less form ("mist 5 30"): fall back to bare numbers in order.
        if (ward == null || unit == null)
        {
            var nums = Rx.Matches(s, @"\d{1,3}");
            if (ward == null && nums.Count >= 1) ward = int.Parse(nums[0].Value);
            if (unit == null && nums.Count >= 2) unit = int.Parse(nums[1].Value);
        }

        if (ward == null) return district;

        var sub  = isSub ? ", Subdivision" : "";
        var kind = isApartment ? "Apartment" : "Plot";
        return unit == null
            ? $"{district}, Ward {ward}{sub}"
            : $"{district}, Ward {ward}, {kind} {unit}{sub}";
    }

    private static int? MatchNum(string s, string pattern)
    {
        var m = Rx.Match(s, pattern);
        return m.Success ? int.Parse(m.Groups[1].Value) : null;
    }
}
