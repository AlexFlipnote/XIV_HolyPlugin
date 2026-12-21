using System;
using System.Linq;
using Dalamud.Plugin.Services;

namespace HoliestFluffiness;

// The "WORLD SLOT DESTINATION bid:fc" form of /hw, shared by the command and by Chain bids so a pasted
// line means exactly what it would mean typed
internal static class HwCommandLine
{
    // One chain line: who bids on which plot, as which buyer. Raw is the line as pasted, for "copy what's left".
    internal sealed record BidLine(string Raw, CharacterRecord Char, string Destination, BidType Type,
        string District, int Ward, int Plot);

    internal static string BidLabel(BidType? type) => type switch
    {
        BidType.FC      => "Free Company",
        BidType.Private => "Private",
        _               => "Open placard only",
    };

    // Takes a trailing "bid", "bid:fc" or "bid:private" ("=" works too) off the destination. The buyer type is
    // null for a plain "bid", which only opens the placard. error is set for a bid word with an unknown type.
    internal static bool TrySplitBid(ref string? destination, out BidType? bidType, out string? error)
    {
        bidType = null;
        error   = null;
        if (string.IsNullOrEmpty(destination)) return false;

        var words = destination.Split(' ', StringSplitOptions.RemoveEmptyEntries).ToList();
        var parts = words[^1].ToLowerInvariant().Split([':', '='], 2);
        if (parts[0] != "bid") return false;

        if (parts.Length == 2)
        {
            bidType = parts[1] switch
            {
                "fc" or "freecompany" or "company"       => BidType.FC,
                "private" or "priv" or "personal" or "p" => BidType.Private,
                _ => null,
            };
            if (bidType == null)
            {
                error = $"Unknown bid type '{parts[1]}', use bid:fc or bid:private.";
                return true;
            }
        }

        words.RemoveAt(words.Count - 1);
        destination = string.Join(' ', words);
        return true;
    }

    // A full bid line, with or without the leading "/hw": a known character, a plain plot address and a buyer
    // type. Null with the reason otherwise.
    internal static BidLine? ParseBidLine(string line, CharacterDb characterDb, IDataManager dataManager, out string? error)
    {
        error = null;
        var raw  = line.Trim();
        var text = raw.StartsWith("/hw ", StringComparison.OrdinalIgnoreCase) ? raw[4..].Trim() : raw;

        var parts = text.Split(' ', 3, StringSplitOptions.RemoveEmptyEntries);
        if (parts.Length < 3) { error = "Needs WORLD SLOT ADDRESS bid:fc or bid:private"; return null; }
        if (!int.TryParse(parts[1], out var slot) || slot < 1 || slot > GameConstants.MaxCharacterSlots)
        {
            error = $"'{parts[1]}' is not a character slot (1-{GameConstants.MaxCharacterSlots})";
            return null;
        }

        var world = WorldResolver.Resolve(parts[0], dataManager) ?? parts[0];
        var rec   = characterDb.GetByWorldAndSlot(world, slot);
        if (rec == null) { error = $"No character in slot {slot} on {world}"; return null; }

        string? destination = parts[2].Trim();
        if (!TrySplitBid(ref destination, out var type, out var bidError))
        {
            error = "Missing bid:fc or bid:private at the end";
            return null;
        }
        if (bidError != null) { error = bidError; return null; }
        if (type is not { } bidType) { error = "Plain 'bid' only opens the placard, use bid:fc or bid:private"; return null; }

        if (LifestreamDestination.ParsePlot(destination) is not { } plot)
        {
            error = $"'{destination}' is not a plot address (district ward plot)";
            return null;
        }

        return new BidLine(raw, rec, destination!, bidType, HousingDistricts.Normalize(plot.District), plot.Ward, plot.Plot);
    }
}
