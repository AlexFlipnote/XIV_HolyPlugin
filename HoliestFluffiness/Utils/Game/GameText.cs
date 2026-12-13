using Dalamud.Plugin.Services;

namespace HoliestFluffiness;

// Strings from the game's own sheets, so UI text matches the client language
internal static class GameText
{
    // A row of the Addon sheet (the game's UI string table), or null when missing
    internal static string? Addon(IDataManager data, uint row) =>
        data.GetExcelSheet<Lumina.Excel.Sheets.Addon>().GetRowOrDefault(row)?.Text.ExtractText();
}
