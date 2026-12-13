using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using Dalamud.Bindings.ImGui;
using Dalamud.Interface.Utility.Raii;
using Dalamud.Plugin.Services;
using HoliestFluffiness.Handlers;
using Lumina.Excel.Sheets;

namespace HoliestFluffiness.Windows;

public sealed partial class NotesWindow : HfThemedWindow
{
    private enum Filter { All, Global, Character, Duty }

    private readonly CharacterDb        characterDb;
    private readonly NotesHandler       notesHandler;
    private readonly IDataManager       dataManager;
    private readonly NotePreviewWindow  notePreviewWindow;

    private string searchText = string.Empty;
    private Filter filter     = Filter.All;
    private int?   selectedId;
    // Unsaved new note; it gets a DB row only on its first real save, so empty "New Note" clicks leave no rows.
    private bool   isDraft;

    // Edit buffers for the attached panel; loaded from the selected record, written back on Save
    private string editTitle    = "";
    private string editContent  = "";
    private bool   editIsGlobal;
    private bool   editEnabled;
    private bool   editPinned;
    private bool   editHideOnCombat;
    private int?   editDutyId;
    private bool   dirty;

    private string dutyPickerSearch = "";
    private List<(uint Id, string Name)>? allDuties;

    private readonly Dictionary<int, string> dutyNameCache = [];

    // "Delete" needs a second click within this window to actually commit
    private double? deleteConfirmExpiresAt;

    public NotesWindow(
        CharacterDb characterDb, NotesHandler notesHandler,
        IDataManager dataManager, NotePreviewWindow notePreviewWindow)
        : base("Notes##HFNotes")
    {
        this.characterDb       = characterDb;
        this.notesHandler      = notesHandler;
        this.dataManager       = dataManager;
        this.notePreviewWindow = notePreviewWindow;

        Size          = new Vector2(520, 420);
        SizeCondition = ImGuiCond.FirstUseEver;
    }

    public override void Draw()
    {
        var visibleNotes = GetFilteredNotes();
        CloseEditPanelIfEditedNoteHidden(visibleNotes);

        DrawList(visibleNotes);
        DrawFooter();

        if (selectedId != null || isDraft)
            DrawAttachedEditPanel();
    }

    // Real (non-draft) note that stopped matching the filter/search or was deleted: save pending edits and close the panel.
    private void CloseEditPanelIfEditedNoteHidden(List<NoteRecord> visibleNotes)
    {
        if (isDraft || selectedId is not int id) return;
        if (visibleNotes.Any(n => n.Id == id)) return;

        SaveIfDirty();
        selectedId = null;
        dirty      = false;
        deleteConfirmExpiresAt = null;
    }

    // ── List ──────────────────────────────────────────────────────────────────

    private List<NoteRecord> GetAllNotesForCharacter()
    {
        var key = notesHandler.CurrentCharacterKey;
        return key != null ? characterDb.GetNotesForCharacter(key) : [.. characterDb.GetAllNotes().Where(n => n.IsGlobal)];
    }

    // Draw runs every frame; the query, filter and sort only rerun when one of their inputs changes
    private List<NoteRecord> filteredCache = [];
    private (int Version, string? Key, Filter Filter, string Search)? filteredFor;

    private List<NoteRecord> GetFilteredNotes()
    {
        var inputs = (characterDb.NotesVersion, notesHandler.CurrentCharacterKey, filter, searchText);
        if (filteredFor == inputs) return filteredCache;
        filteredCache = BuildFilteredNotes();
        filteredFor   = inputs;
        return filteredCache;
    }

    private List<NoteRecord> BuildFilteredNotes()
    {
        var all = GetAllNotesForCharacter();

        IEnumerable<NoteRecord> filtered = filter switch
        {
            Filter.Global    => all.Where(n => n.IsGlobal),
            Filter.Character => all.Where(n => !n.IsGlobal),
            Filter.Duty      => all.Where(n => n.DutyId != null),
            _                => all,
        };

        if (!string.IsNullOrEmpty(searchText))
            filtered = filtered.Where(n =>
                n.Title.Contains(searchText, StringComparison.OrdinalIgnoreCase) ||
                n.Content.Contains(searchText, StringComparison.OrdinalIgnoreCase));

        return [.. SortNotes(filtered)];
    }

    // Title then creation date, not last-edited, so editing a note doesn't jump it to the top.
    private static IEnumerable<NoteRecord> SortNotes(IEnumerable<NoteRecord> notes) => notes
        .OrderByDescending(n => n.Pinned)
        .ThenBy(n => n.Title, StringComparer.OrdinalIgnoreCase)
        .ThenBy(n => n.CreatedAt);

    // Popout pages through peers: notes on the same duty, or other general notes. Not the main list's filter/search.
    private List<NoteRecord> GetPopoutPeers(NoteRecord n) =>
        [.. SortNotes(GetAllNotesForCharacter().Where(x => x.DutyId == n.DutyId))];

    private void DrawList(List<NoteRecord> notes)
    {
        var footerH = ImGui.GetStyle().ItemSpacing.Y + ImGui.GetFrameHeightWithSpacing() + 4f;
        var listH   = ImGui.GetContentRegionAvail().Y - footerH;

        if (notes.Count == 0)
        {
            DrawEmptyState(listH);
            return;
        }

        ImGui.BeginChild("##noteslist", new Vector2(0, listH));
        foreach (var n in notes)
            DrawNoteRow(n);
        ImGui.EndChild();
    }

    // One invisible Selectable spanning all lines with the text drawn on top, so the entry hovers as one row.
    private void DrawNoteRow(NoteRecord n)
    {
        var isSelected  = selectedId == n.Id;
        var lineH       = ImGui.GetTextLineHeight();
        const float topPad = 3f, lineGap = 2f, bottomPad = 3f, indent = 8f;
        var hasDutyLine = n.DutyId != null;
        var lineCount   = hasDutyLine ? 3 : 2;
        var rowH = topPad + lineH * lineCount + lineGap * (lineCount - 1) + bottomPad;

        var rowStart = ImGui.GetCursorPos();

        bool clicked;
        using (ImRaii.PushColor(ImGuiCol.Header,        isSelected ? Theme.ColGoldMid : Vector4.Zero).Push(ImGuiCol.HeaderHovered, Theme.ColGoldSub).Push(ImGuiCol.HeaderActive,  Theme.ColGoldMid))
        {
            // No SpanAllColumns: it's meant for tables and breaks scroll-wheel hit-testing in a plain child.
            clicked = ImGui.Selectable($"##noterow{n.Id}", isSelected, ImGuiSelectableFlags.None, new Vector2(0, rowH));
        }

        if (clicked)
            SelectNote(isSelected ? null : n.Id);
        if (ImGui.IsItemHovered() && ImGui.IsMouseClicked(ImGuiMouseButton.Right))
            ImGui.OpenPopup($"##notectx{n.Id}");
        DrawContextMenu(n);

        var rowEnd = ImGui.GetCursorPos();

        // Gold = will auto-show in popouts ("Popout" setting on), plain white = won't
        ImGui.SetCursorPos(new Vector2(rowStart.X + indent, rowStart.Y + topPad));
        Ui.ColoredText(n.Enabled ? Theme.ColGold : Theme.ColWhite, n.Pinned ? $"* {n.Title}" : n.Title);

        var scopeY = rowStart.Y + topPad + lineH + lineGap;
        ImGui.SetCursorPos(new Vector2(rowStart.X + indent, scopeY));
        Ui.DimmedText(NoteScopeLine(n));

        if (hasDutyLine)
        {
            // Muted gold so the duty line reads as a tag, distinct from the scope line.
            ImGui.SetCursorPos(new Vector2(rowStart.X + indent, scopeY + lineH + lineGap));
            Ui.ColoredText(Theme.ColWhiteDim, $"- {DutyName(n.DutyId!.Value)}");
        }

        ImGui.SetCursorPos(rowEnd);
        ImGui.Spacing();
    }

    private void DrawContextMenu(NoteRecord n)
    {
        if (!Widgets.BeginContextMenu($"##notectx{n.Id}", n.Title)) return;

        // Popping out again (even a different note) refocuses the existing popout.
        if (ImGui.MenuItem("Popout"))
            notePreviewWindow.Show(GetPopoutPeers(n), n.Id);

        if (ImGui.MenuItem("Duplicate"))
        {
            var copy = new NoteRecord
            {
                Author    = n.Author,
                Title     = $"{n.Title} (Copy)",
                Content   = n.Content,
                IsGlobal  = n.IsGlobal,
                Enabled   = n.Enabled,
                Pinned    = n.Pinned,
                DutyId    = n.DutyId,
                CreatedAt = DateTime.UtcNow,
            };
            characterDb.AddNote(copy);
            notePreviewWindow.NotifyCreated(copy);
        }

        if (ImGui.MenuItem("Delete"))
        {
            characterDb.DeleteNote(n.Id);
            if (selectedId == n.Id) { selectedId = null; dirty = false; }
            notePreviewWindow.NotifyDeleted(n.Id);
        }

        ImGui.EndPopup();
    }

    private static string NoteScopeLine(NoteRecord n)
    {
        return n.IsGlobal ? $"Global ({n.Author})" : $"{n.Author} (This character)";
    }

    private string DutyName(int dutyId)
    {
        if (dutyNameCache.TryGetValue(dutyId, out var cached)) return cached;
        var name = dataManager.GetExcelSheet<ContentFinderCondition>().GetRowOrDefault((uint)dutyId)?.Name.ExtractText();
        var resolved = string.IsNullOrEmpty(name) ? $"Duty #{dutyId}" : name;
        dutyNameCache[dutyId] = resolved;
        return resolved;
    }

    private List<(uint Id, string Name)> GetAllDuties()
    {
        if (allDuties != null) return allDuties;
        var sheet = dataManager.GetExcelSheet<ContentFinderCondition>();
        allDuties = sheet == null
            ? []
            : [.. sheet
                .Select(c => (c.RowId, Name: c.Name.ExtractText()))
                .Where(c => !string.IsNullOrEmpty(c.Name))
                .OrderBy(c => c.Name)];
        return allDuties;
    }

    // Reserves the same height the list would have used, so the footer never shifts
    private static void DrawEmptyState(float height)
    {
        ImGui.BeginChild("##notesempty", new Vector2(0, height));
        const string text = "No notes yet.";
        var avail = ImGui.GetContentRegionAvail();
        var size  = ImGui.CalcTextSize(text);
        ImGui.SetCursorPos(new Vector2(Math.Max(0, (avail.X - size.X) / 2f), Math.Max(0, (avail.Y - size.Y) / 2f)));
        Ui.DimmedText(text);
        ImGui.EndChild();
    }

    // ── Footer ────────────────────────────────────────────────────────────────

    private void DrawFooter()
    {
        const string newNoteLabel = "New Note";
        const float  margin       = 8f;

        ImGui.SetCursorPosX(margin);
        using (Styles.GoldButton())
        {
            if (ImGui.Button(newNoteLabel))
                CreateNote();
        }

        ImGui.SameLine();
        using (Styles.SearchInput())
        {
            var searchW = ImGui.GetContentRegionAvail().X - margin;
            ImGui.SetNextItemWidth(searchW);
            ImGui.InputTextWithHint("##notessearch", SearchHint(), ref searchText, 64);
        }

        // Right-click the search box to pick a filter; the hint text shows the active one.
        if (ImGui.IsItemHovered() && ImGui.IsMouseClicked(ImGuiMouseButton.Right))
            ImGui.OpenPopup("##notesfilterpopup");
        DrawFilterPopup();
    }

    private static string FilterLabel(Filter f) => f switch
    {
        Filter.Global    => "Global",
        Filter.Character => "This Character",
        Filter.Duty      => "Duty-bound",
        _                => "All Notes",
    };

    private string SearchHint() => filter switch
    {
        Filter.Global    => "Search global notes...",
        Filter.Character => "Search this character's notes...",
        Filter.Duty      => "Search duty-bound notes...",
        _                => "Search... (right-click to filter)",
    };

    private void DrawFilterPopup()
    {
        if (ImGui.BeginPopup("##notesfilterpopup"))
        {
            foreach (var tab in Enum.GetValues<Filter>())
                if (ImGui.Selectable(FilterLabel(tab), filter == tab))
                    filter = tab;
            ImGui.EndPopup();
        }
    }

    private void CreateNote()
    {
        SaveIfDirty();

        selectedId   = null;
        isDraft      = true;
        dirty        = false;
        editTitle    = "New note";
        editContent  = "";
        editIsGlobal = false;
        editEnabled  = false;
        editPinned   = false;
        editHideOnCombat = false;
        editDutyId   = null;
        deleteConfirmExpiresAt = null;
    }

    // ── Selection / edit buffers ─────────────────────────────────────────────

    private void SelectNote(int? id)
    {
        SaveIfDirty();

        selectedId = id;
        isDraft    = false;
        dirty      = false;

        if (id == null) return;

        var note = characterDb.GetAllNotes().FirstOrDefault(n => n.Id == id);
        if (note == null) { selectedId = null; return; }

        editTitle    = note.Title;
        editContent  = note.Content;
        editIsGlobal = note.IsGlobal;
        editEnabled  = note.Enabled;
        editPinned   = note.Pinned;
        editHideOnCombat = note.HideOnCombat;
        editDutyId   = note.DutyId;
        deleteConfirmExpiresAt = null;
    }

    // Handles both paths: a dirty draft is only ever written to the database here, on its first
    // save, and a dirty existing note is written back to its row. An untouched draft is dropped.
    private void SaveIfDirty()
    {
        if (!dirty)
        {
            isDraft = false;
            return;
        }

        if (isDraft)
        {
            var note = new NoteRecord
            {
                Author       = notesHandler.CurrentCharacterKey ?? "",
                Title        = editTitle,
                Content      = editContent,
                IsGlobal     = editIsGlobal,
                Enabled      = editEnabled,
                Pinned       = editPinned,
                HideOnCombat = editHideOnCombat,
                DutyId       = editDutyId,
                CreatedAt    = DateTime.UtcNow,
            };
            characterDb.AddNote(note);
            selectedId = note.Id;
            isDraft    = false;
            dirty      = false;
            notePreviewWindow.NotifyCreated(note);
            return;
        }

        if (selectedId is not int id) return;

        var existing = characterDb.GetAllNotes().FirstOrDefault(n => n.Id == id);
        if (existing == null) return;

        existing.Title        = editTitle;
        existing.Content      = editContent;
        existing.IsGlobal     = editIsGlobal;
        existing.Enabled      = editEnabled;
        existing.Pinned       = editPinned;
        existing.HideOnCombat = editHideOnCombat;
        existing.DutyId       = editDutyId;
        existing.UpdatedAt    = DateTime.UtcNow;
        characterDb.UpdateNote(existing);
        notePreviewWindow.NotifyUpdated(existing);
        dirty = false;
    }

    private void DeleteSelected()
    {
        if (isDraft)
        {
            isDraft    = false;
            selectedId = null;
            dirty      = false;
            return;
        }

        if (selectedId is not int id) return;
        characterDb.DeleteNote(id);
        selectedId = null;
        dirty      = false;
        notePreviewWindow.NotifyDeleted(id);
    }
}
