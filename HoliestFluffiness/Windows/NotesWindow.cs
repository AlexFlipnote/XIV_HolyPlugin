using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using Dalamud.Bindings.ImGui;
using Dalamud.Interface;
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

    protected override void DrawContent()
    {
        DrawFilter();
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
            Ui.EmptyState("##notesempty", filter == Filter.All && searchText.Length == 0 ? "No notes yet." : "No notes match.", listH);
            return;
        }

        ImGui.BeginChild("##noteslist", new Vector2(0, listH));
        foreach (var n in notes)
            DrawNoteRow(n);
        ImGui.EndChild();
    }

    private void DrawNoteRow(NoteRecord n)
    {
        var isSelected = selectedId == n.Id;
        var lineH      = ImGui.GetTextLineHeight();

        ImGui.SetCursorPosX(ImGui.GetCursorPosX() + 8f);
        var clicked = Widgets.Card($"##noterow{n.Id}", lineH * 2f + 14f, isSelected, out var min, out var max);
        if (clicked)
            SelectNote(isSelected ? null : n.Id);
        if (ImGui.IsItemHovered() && ImGui.IsMouseClicked(ImGuiMouseButton.Right))
            ImGui.OpenPopup($"##notectx{n.Id}");

        var dl    = ImGui.GetWindowDrawList();
        var right = max.X - 10f;
        if (n.Pinned)
        {
            Widgets.Icon(dl, FontAwesomeIcon.Thumbtack, new Vector2(max.X - 16f, (min.Y + max.Y) / 2f), Theme.ColWhiteDim, 0.8f);
            right -= 20f;
        }

        // Gold = will auto-show in popouts ("Popout" setting on), plain white = won't
        var room = right - min.X - 10f;
        dl.AddText(new Vector2(min.X + 10f, min.Y + 6f), ImGui.GetColorU32(n.Enabled ? Theme.ColGold : Theme.ColWhite), Widgets.Ellipsize(n.Title, room));
        var line = n.DutyId is int duty ? $"{DutyName(duty)}, {NoteScopeLine(n)}" : NoteScopeLine(n);
        dl.AddText(new Vector2(min.X + 10f, min.Y + 8f + lineH), ImGui.GetColorU32(Theme.ColWhiteDim), Widgets.Ellipsize(line, room));

        DrawContextMenu(n);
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

    // ── Footer ────────────────────────────────────────────────────────────────

    private void DrawFooter()
    {
        const string newNoteLabel = "New Note";
        const float  margin       = 8f;

        ImGui.SetCursorPosX(margin);
        using (Styles.PrimaryButton())
        {
            if (Widgets.Button(FontAwesomeIcon.Plus, newNoteLabel))
                CreateNote();
        }

        ImGui.SameLine();
        Widgets.SearchField("##notessearch", "Search...", ref searchText, ImGui.GetContentRegionAvail().X - margin);
    }

    private static readonly string[] FilterNames = ["All", "Global", "This character", "Duty"]; // same order as Filter

    private void DrawFilter()
    {
        ImGui.Dummy(new Vector2(0, 2));
        ImGui.SetCursorPosX(ImGui.GetCursorPosX() + 8f);
        filter = (Filter)Widgets.Segmented("notesfilter", FilterNames, (int)filter);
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
