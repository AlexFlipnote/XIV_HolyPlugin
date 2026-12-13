using System;
using System.Collections.Generic;
using System.Linq;
using Dalamud.Plugin.Services;
using Lumina.Excel.Sheets;

namespace HoliestFluffiness;

internal static class HousingDistricts
{
    // One row per residential district, in the fixed order every list and walk uses.
    // Gateway: the main-city aetheryte whose "Residential District Aethernet" menu leads there (IDs match
    // Lifestream's ResidentialAetheryteKind), and the territory that aetheryte stands in.
    // LandSet: the HousingLandSet row holding per-plot sizes. Keyword: matches in-game location strings.
    internal sealed record District(string Name, ushort TerritoryId, uint GatewayAetheryteId, ushort GatewayTerritoryId,
        uint LandSetId, string Keyword);

    internal static readonly District[] All =
    [
        new("Mist",              339, 8,   129, 0, "Mist"),      // Limsa Lominsa Lower Decks
        new("The Lavender Beds", 340, 2,   132, 1, "Lavender"),  // New Gridania
        new("The Goblet",        341, 9,   130, 2, "Goblet"),    // Ul'dah - Steps of Nald
        new("Shirogane",         641, 111, 628, 3, "Shirogane"), // Kugane
        new("Empyreum",          979, 70,  418, 4, "Empyreum"),  // Foundation
    ];

    internal static readonly string[] Names = [.. All.Select(d => d.Name)];

    internal static readonly Dictionary<string, ushort> TerritoryIds        = All.ToDictionary(d => d.Name, d => d.TerritoryId);
    internal static readonly Dictionary<string, uint>   GatewayAetheryteIds = All.ToDictionary(d => d.Name, d => d.GatewayAetheryteId);
    internal static readonly Dictionary<string, ushort> GatewayTerritoryIds = All.ToDictionary(d => d.Name, d => d.GatewayTerritoryId);

    // Housing interior territory types mapped to their outdoor district territory, for zone preload.
    internal static readonly Dictionary<uint, uint> InteriorToOutdoor = new()
    {
        // Mist
        [282] = 339, [283] = 339, [284] = 339, [384] = 339, [423] = 339, [573] = 339, [608] = 339,
        // Lavender Beds
        [342] = 340, [343] = 340, [344] = 340, [385] = 340, [425] = 340, [574] = 340, [609] = 340,
        // The Goblet
        [345] = 341, [346] = 341, [347] = 341, [386] = 341, [424] = 341, [575] = 341, [610] = 341,
        // Shirogane
        [649] = 641, [650] = 641, [651] = 641, [652] = 641, [653] = 641, [654] = 641, [655] = 641,
        // Empyreum
        [980] = 979, [981] = 979, [982] = 979, [983] = 979, [984] = 979, [985] = 979, [999] = 979,
    };

    // Housing interior territory types the doorbell watches. Deliberately distinct from
    // InteriorToOutdoor: it omits apartment lobbies and includes the newer Minimalist house zones.
    internal static readonly HashSet<uint> DoorbellTerritories =
    [
        282, 283, 284, 384, 608,  // Mist
        342, 343, 344, 385, 609,  // Lavender Beds
        345, 346, 347, 386, 610,  // Goblet
        649, 650, 651, 652, 655,  // Shirogane
        980, 981, 982, 983, 999,  // Empyreum
        1249, 1250, 1251,          // Minimalist
        1374, 1375, 1376,          // Minimalist Dark (7.5)
    ];

    internal static string? FromTerritoryId(ushort id) => All.FirstOrDefault(d => d.TerritoryId == id)?.Name;

    // Fuzzy match from in-game location strings (e.g. "The Lavender Beds (Ward 3)"); also normalizes
    // legacy records missing the "The" prefix.
    internal static string Normalize(string raw) =>
        All.FirstOrDefault(d => raw.Contains(d.Keyword, StringComparison.OrdinalIgnoreCase))?.Name ?? raw;

    // Per-plot size (S/M/L) by district + 0-based plot index, from the HousingLandSet sheet since
    // the ward-info wire data lacks it.
    internal static byte? PlotSize(IDataManager dataManager, short territoryTypeId, int plotIndex)
    {
        if (All.FirstOrDefault(d => d.TerritoryId == territoryTypeId) is not { } district) return null;
        var row = dataManager.GetExcelSheet<HousingLandSet>().GetRowOrDefault(district.LandSetId);
        if (row is null || plotIndex < 0 || plotIndex >= row.Value.LandSet.Count) return null;
        return row.Value.LandSet[plotIndex].PlotSize;
    }
}
