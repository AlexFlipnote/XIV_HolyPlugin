using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using Dalamud.Bindings.ImGui;
using Dalamud.Interface;
using Dalamud.Interface.Utility.Raii;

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
    // The lines are as dark as the window, so they read as gaps between the rows. Right-click a header to hide or reset columns.
    internal const ImGuiTableFlags Lines = ImGuiTableFlags.Hideable | ImGuiTableFlags.Reorderable | ImGuiTableFlags.BordersInnerH | ImGuiTableFlags.BordersInnerV | ImGuiTableFlags.NoBordersInBody;

    internal const ImGuiTableFlags DefaultFlags = ImGuiTableFlags.Sortable
        | ImGuiTableFlags.Resizable
        | ImGuiTableFlags.Hideable
        | ImGuiTableFlags.Reorderable
        | ImGuiTableFlags.ScrollY
        | Lines
        | ImGuiTableFlags.SizingStretchProp;

    // Every column at its natural width, scrolling sideways instead of squeezing headers
    internal const ImGuiTableFlags FitScrollFlags = (DefaultFlags & ~ImGuiTableFlags.SizingStretchProp)
        | ImGuiTableFlags.SizingFixedFit
        | ImGuiTableFlags.ScrollX;

    // Last-sorted list reference per table, so a caller swapping in a rebuilt list gets re-sorted;
    // ImGui's SpecsDirty only fires on user sort changes.
    private static readonly Dictionary<string, object?> lastSortedRows = new();

    // Auto width: picking "Size all columns" or ticking "Auto-fit columns" in the header menu keeps every column fitted to its content from
    // then on, until the user drags a column border. Remembered per table across sessions.
    private static unsafe void ApplyAutoWidths(string tableId, int columnCount)
    {
        if (Theme.Config?.AutoWidthTables.Contains(tableId) != true) return;
        var table = ImGuiP.GetCurrentTable();
        for (int i = 0; i < columnCount; i++)
        {
            // One frame's worth of what the menu entry itself queues; off-screen columns need their items
            // submitted too, or they would measure as empty
            var column = &table.Columns.Data[i];
            column->CannotSkipItemsQueue = 1;
            column->AutoFitQueue         = 1;
        }
    }

    // Puts a checkable "Auto-fit columns" at the top of ImGui's own header menu. Beginning the same popup first
    // makes ImGui append its entries below ours, so this must run before the first row, where it draws them.
    private static void DrawAutoWidthMenuItem(string tableId)
    {
        if (Theme.Config is not { } config) return;
        var table = ImGuiP.GetCurrentTable();
        if (!table.Flags.HasFlag(ImGuiTableFlags.Resizable)) return;
        if (!table.IsContextPopupOpen || table.InstanceCurrent != table.InstanceInteracted) return;

        // Same id and flags as TableUpdateLayout uses
        var popupId = ImGuiP.ImHashStr("##ContextMenu", seed: table.ID);
        if (!ImGuiP.BeginPopupEx(popupId, ImGuiWindowFlags.AlwaysAutoResize | ImGuiWindowFlags.NoTitleBar | ImGuiWindowFlags.NoSavedSettings))
            return;

        var isAuto = config.AutoWidthTables.Contains(tableId);
        if (ImGui.MenuItem("Auto-fit columns##hfautofit", "", isAuto))
        {
            if (isAuto) config.AutoWidthTables.Remove(tableId);
            else config.AutoWidthTables.Add(tableId);
            config.Save();
        }
        ImGui.Separator();
        ImGui.EndPopup();
    }

    // Call after the first row: ImGui handles border drags and draws the header menu while laying that out
    private static unsafe void TrackAutoWidths(string tableId, int columnCount)
    {
        if (Theme.Config is not { } config) return;
        var table = ImGuiP.GetCurrentTable();

        if (config.AutoWidthTables.Contains(tableId))
        {
            // A plain click on a border isn't a resize yet
            if (table.ResizedColumn != -1 && ImGui.IsMouseDragging(ImGuiMouseButton.Left, 1f))
            {
                config.AutoWidthTables.Remove(tableId);
                config.Save();
            }
            return;
        }

        // Only "Size all columns" leaves exactly this value on every visible column at this point: the fit of a
        // new table counts down 3, 1, 0, and sizing a single column touches just that one
        var visible = 0;
        for (int i = 0; i < columnCount; i++)
        {
            var column = &table.Columns.Data[i];
            if (column->IsEnabled == 0) continue;
            if (column->AutoFitQueue != 1 << 1) return;
            visible++;
        }
        if (visible == 0) return;

        config.AutoWidthTables.Add(tableId);
        config.Save();
    }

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

    // Makes the row a strip of its own and lights it up under the mouse. Right after TableNextRow is fine for one
    // line rows, taller ones need it after the last cell.
    internal static void PaintRow()
    {
        ImGui.TableSetBgColor(ImGuiTableBgTarget.RowBg0, ImGui.GetColorU32(Theme.Fade(Theme.ColCard)));
        if (!ImGui.IsWindowHovered()) return;
        var table  = ImGuiP.GetCurrentTable();
        var mouse  = ImGui.GetMousePos();
        var bottom = MathF.Max(table.RowPosY2, table.RowPosY1 + ImGui.GetTextLineHeight() + table.CellPaddingY * 2f);
        // BgClipRect starts under the frozen header, or rows scrolled behind it light up too
        if (mouse.Y < MathF.Max(table.RowPosY1, table.BgClipRect.Min.Y) || mouse.Y >= bottom) return;
        if (mouse.X < table.InnerClipRect.Min.X || mouse.X >= table.InnerClipRect.Max.X) return;
        ImGui.TableSetBgColor(ImGuiTableBgTarget.RowBg1, ImGui.GetColorU32(Theme.ColRowHov));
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

        using var padding = ImRaii.PushStyle(ImGuiStyleVar.CellPadding, UiConst.CellPadding);
        if (!ImGui.BeginTable(tableId, columns.Count, tableFlags, new Vector2(0, tableH)))
            return false;

        ImGui.TableSetupScrollFreeze(0, 1);
        foreach (var col in columns)
        {
            // Header-less columns have no menu entry, so hiding one would be irreversible
            var flags = col.Label.StartsWith("##", StringComparison.Ordinal) ? col.Flags | ImGuiTableColumnFlags.NoHide : col.Flags;
            ImGui.TableSetupColumn(col.Label, flags, col.WidthOrWeight, col.UserId);
        }

        int leftmostIdx;
        using (Styles.TableHeader())
        {
            // Must run before the first row: ImGui locks the layout there and rejects width changes after
            DrawAutoWidthMenuItem(tableId);
            ApplyAutoWidths(tableId, columns.Count);

            ImGui.TableNextRow(ImGuiTableRowFlags.Headers);
            TrackAutoWidths(tableId, columns.Count);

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

        // Selectables grow by half the spacing each way, so this makes them fill the row
        // Has to be popped before EndTable; a scrolling table is a child window and ImGui complains otherwise
        using (ImRaii.PushStyle(ImGuiStyleVar.ItemSpacing, new Vector2(ImGui.GetStyle().ItemSpacing.X, UiConst.CellPadding.Y * 2f)))
        {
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
                PaintRow();
            }
        }

        ImGui.EndTable();
        return true;
    }
}

public partial class ConfigWindow
{
    // Filter + Refresh row; trailing draws extra controls after the button
    private void DrawTableToolbar(ref string filter, string filterId, Action onRefresh, string refreshId, Action? trailing = null) =>
        DrawTableToolbar(ref filter, filterId, () =>
        {
            using (ButtonStyle())
            {
                if (Widgets.Button(FontAwesomeIcon.Sync, refreshId)) onRefresh();
            }
            if (trailing != null) { ImGui.SameLine(); trailing(); }
        });

    // Filter row for lists that only change from their own page, so there is nothing to refresh
    private void DrawTableToolbar(ref string filter, string filterId, Action controls)
    {
        SectionRow();
        Widgets.SearchField(filterId, "Filter...", ref filter, 200f, 128);
        ImGui.SameLine();
        controls();

        ImGui.Dummy(new Vector2(0, 2));
    }
}
