using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using Dalamud.Bindings.ImGui;

namespace HoliestFluffiness.Windows;

// A column in a DrawDataTable. SortKey == null marks a non-sortable column (pair with
// ImGuiTableColumnFlags.NoSort, e.g. a trailing Actions column).
public readonly record struct TableColumn<T>(
    string Label,
    uint UserId,
    ImGuiTableColumnFlags Flags,
    float WidthOrWeight,
    Func<T, IComparable>? SortKey,
    Action<T> DrawCell);

// Hideable/Reorderable columns get show/hide, drag-reorder and reset from ImGui's right-click header
// menu, persisted via its table-settings ini keyed on tableId.
internal static class ConfigTable
{
    internal const ImGuiTableFlags DefaultFlags = ImGuiTableFlags.Sortable
        | ImGuiTableFlags.Resizable
        | ImGuiTableFlags.Hideable
        | ImGuiTableFlags.Reorderable
        | ImGuiTableFlags.ScrollY
        | ImGuiTableFlags.BordersInnerV
        | ImGuiTableFlags.RowBg
        | ImGuiTableFlags.SizingStretchProp;

    // Every column at its natural width, scrolling sideways instead of squeezing headers
    internal const ImGuiTableFlags FitScrollFlags = (DefaultFlags & ~ImGuiTableFlags.SizingStretchProp)
        | ImGuiTableFlags.SizingFixedFit
        | ImGuiTableFlags.ScrollX;

    // Last-sorted list reference per table, so a caller swapping in a rebuilt list gets re-sorted;
    // ImGui's SpecsDirty only fires on user sort changes.
    private static readonly Dictionary<string, object?> lastSortedRows = new();

    // Tables whose column widths go back to their defaults on the next draw. Only widths:
    // ImGui's own reset would also unhide and reorder columns, which users set on purpose.
    private static readonly HashSet<string> pendingWidthResets = [];

    internal static void RequestWidthReset(string tableId) => pendingWidthResets.Add(tableId);

    // The leftmost visible column has no left divider for margin, so it needs a nudge.
    // Reordering can change which one that is, so find it fresh each frame by screen X.
    // Must be called inside a table, on the row whose columns are being measured.
    internal static int LeftmostVisibleColumn(int columnCount)
    {
        int leftmostIdx = 0;
        float leftmostX = float.MaxValue;
        for (int i = 0; i < columnCount; i++)
        {
            ImGui.TableSetColumnIndex(i);
            if (!ImGui.TableGetColumnFlags(i).HasFlag(ImGuiTableColumnFlags.IsVisible)) continue;
            var x = ImGui.GetCursorScreenPos().X;
            if (x < leftmostX) { leftmostX = x; leftmostIdx = i; }
        }
        return leftmostIdx;
    }

    public static bool DrawDataTable<T>(
        string tableId,
        IReadOnlyList<TableColumn<T>> columns,
        ref List<T> rows,
        Func<T, IComparable> stableTieBreak,
        Func<T, bool>? filter = null,
        ImGuiTableFlags tableFlags = DefaultFlags,
        float? heightOverride = null)
    {
        var tableH = Math.Max(50f, heightOverride ?? ImGui.GetContentRegionAvail().Y - 4f);

        if (!ImGui.BeginTable(tableId, columns.Count, tableFlags, new Vector2(0, tableH)))
            return false;

        ImGui.TableSetupScrollFreeze(0, 1);
        foreach (var col in columns)
        {
            // Header-less columns have no menu entry, so hiding one would be irreversible
            var flags = col.Label.StartsWith("##", StringComparison.Ordinal) ? col.Flags | ImGuiTableColumnFlags.NoHide : col.Flags;
            ImGui.TableSetupColumn(col.Label, flags, col.WidthOrWeight, col.UserId);
        }

        // Must run before the first row: ImGui locks the layout there and rejects width changes after
        if (pendingWidthResets.Remove(tableId))
        {
            var table = ImGuiP.GetCurrentTable();
            for (int i = 0; i < columns.Count; i++)
            {
                var col = columns[i];
                if (col.Flags.HasFlag(ImGuiTableColumnFlags.WidthFixed) && col.WidthOrWeight > 0)
                {
                    ImGuiP.TableSetColumnWidth(i, col.WidthOrWeight);
                    continue;
                }
                // What TableSetColumnWidthAutoAll does per column. TableSetColumnWidthAutoSingle can't be used
                // in a loop: it stores one column index on the table, so each call replaces the last.
                unsafe
                {
                    var column = &table.Columns.Data[i];
                    column->CannotSkipItemsQueue = 1 << 0;
                    column->AutoFitQueue         = 1 << 1;
                }
            }
        }

        int leftmostIdx;
        using (Styles.TableHeader())
        {
            ImGui.TableNextRow(ImGuiTableRowFlags.Headers);

            leftmostIdx = LeftmostVisibleColumn(columns.Count);

            for (int i = 0; i < columns.Count; i++)
            {
                var col = columns[i];
                ImGui.TableSetColumnIndex(i);
                if (i == leftmostIdx)
                    ImGui.SetCursorPosX(ImGui.GetCursorPosX() + 8f);
                ImGui.TableHeader(col.Flags.HasFlag(ImGuiTableColumnFlags.NoHeaderLabel) ? "" : col.Label);
            }
        }

        var sortSpecs = ImGui.TableGetSortSpecs();
        bool rowsSwapped = !lastSortedRows.TryGetValue(tableId, out var lastRows) || !ReferenceEquals(lastRows, rows);
        if ((sortSpecs.SpecsDirty || rowsSwapped) && sortSpecs.SpecsCount > 0)
        {
            var spec = sortSpecs.Specs;
            var sortCol = columns.FirstOrDefault(c => c.UserId == spec.ColumnUserID);
            if (sortCol.SortKey != null)
            {
                bool desc = spec.SortDirection == ImGuiSortDirection.Descending;
                var key = sortCol.SortKey!;
                rows = [.. (desc
                    ? rows.OrderByDescending(key).ThenBy(stableTieBreak)
                    : rows.OrderBy(key).ThenBy(stableTieBreak))];
            }
            sortSpecs.SpecsDirty = false;
        }
        lastSortedRows[tableId] = rows;

        foreach (var row in rows)
        {
            if (filter != null && !filter(row)) continue;

            ImGui.TableNextRow();
            for (int i = 0; i < columns.Count; i++)
            {
                ImGui.TableNextColumn();
                if (i == leftmostIdx)
                    ImGui.SetCursorPosX(ImGui.GetCursorPosX() + 8f);
                columns[i].DrawCell(row);
            }
        }

        ImGui.EndTable();
        return true;
    }
}

public partial class ConfigWindow
{
    // Filter + Refresh row, shared by every table section
    // tableId adds a button that puts that table's column widths back to their defaults
    // trailing draws extra controls at the end of the row, after the shared buttons
    private void DrawTableToolbar(ref string filter, string filterId, Action onRefresh, string refreshId, string? tableId = null, Action? trailing = null)
    {
        SectionRow();
        ImGui.SetNextItemWidth(180f);
        using (InputStyle())
        {
            ImGui.InputText(filterId, ref filter, 128);
        }
        ImGui.SameLine();
        using (ButtonStyle())
        {
            if (ImGui.Button(refreshId)) onRefresh();
            if (tableId != null)
            {
                ImGui.SameLine();
                if (ImGui.Button($"Reset widths##{tableId}")) ConfigTable.RequestWidthReset(tableId);
                if (ImGui.IsItemHovered()) Ui.Tooltip("Put every column back to its default width. Hidden columns and column order stay as they are.");
            }
        }
        if (trailing != null) { ImGui.SameLine(); trailing(); }

        ImGui.Dummy(new Vector2(0, 2));
    }
}
