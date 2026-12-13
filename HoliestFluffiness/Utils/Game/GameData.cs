using Dalamud.Plugin.Services;
using Lumina.Excel.Sheets;

namespace HoliestFluffiness;

// Lookups in the game's own sheets. Every lookup tolerates a missing row instead of throwing.
internal static class GameData
{
    // A row of the Addon sheet (the game's UI string table, in the client language), or null when missing
    internal static string? AddonText(IDataManager data, uint row) =>
        data.GetExcelSheet<Addon>().GetRowOrDefault(row)?.Text.ExtractText();

    // The duty (ContentFinderCondition row) a territory belongs to, or null outside instanced content
    internal static ContentFinderCondition? DutyFor(IDataManager data, uint territoryId) =>
        data.GetExcelSheet<TerritoryType>().TryGetRow(territoryId, out var territory)
        && territory.ContentFinderCondition.ValueNullable is { RowId: > 0 } duty
            ? duty
            : null;
}
