using System;
using System.Collections.Generic;
using System.Numerics;
using Dalamud.Bindings.ImGui;
using Dalamud.Interface;

namespace HoliestFluffiness.Windows;

public class NotePreviewWindow : HfWindow
{
    private const string IdSuffix = "###HFNotePreview";

    private List<NoteRecord> notes = [];
    private int pageIndex;
    // DutyId shared by all current pages; lets NotifyCreated tell whether a new note belongs here.
    private int? groupDutyId;
    // Set when UpdateDutyPreview closed the window (all notes hidden for combat), so a wipe can reopen it
    // without reopening one the user closed.
    private bool autoClosedForCombat;

    public NotePreviewWindow() : base("Notes" + IdSuffix)
    {
        Size               = new Vector2(360, 220);
        SizeCondition      = ImGuiCond.FirstUseEver;
    }

    // Right-click > Popout. startId picks the page; popping out again refocuses instead of stacking another popup.
    public void Show(List<NoteRecord> notesToShow, int? startId = null)
    {
        if (notesToShow.Count == 0) return;
        notes       = notesToShow;
        groupDutyId = notesToShow[0].DutyId;
        autoClosedForCombat = false;
        pageIndex   = startId is int id ? Math.Max(0, notes.FindIndex(n => n.Id == id)) : 0;
        UpdateTitle();
        IsOpen = true;
    }

    // Updates an open duty popout as combat starts or a wipe happens. Never touches a popout showing
    // something else, and never reopens one the user closed.
    public void UpdateDutyPreview(List<NoteRecord> notesToShow, int? dutyId)
    {
        if (groupDutyId != dutyId || !(IsOpen || autoClosedForCombat)) return;

        if (notesToShow.Count == 0)
        {
            notes = [];
            IsOpen = false;
            autoClosedForCombat = true;
            return;
        }

        autoClosedForCombat = false;
        var currentId = pageIndex < notes.Count ? notes[pageIndex].Id : (int?)null;
        notes     = notesToShow;
        pageIndex = currentId is int id ? notes.FindIndex(n => n.Id == id) : -1;
        if (pageIndex < 0) pageIndex = 0;
        UpdateTitle();
        IsOpen = true;
    }

    private void UpdateTitle() =>
        WindowName = (pageIndex < notes.Count ? notes[pageIndex].Title : "Notes") + IdSuffix;

    // Not user-invoked: these keep an open popout current as notes change in NotesWindow. Only Show() opens it.

    // Only appends if the new note actually belongs to the group currently being paged through.
    public void NotifyCreated(NoteRecord created)
    {
        if (!IsOpen || created.DutyId != groupDutyId) return;
        notes.Add(created);
    }

    public void NotifyUpdated(NoteRecord updated)
    {
        var idx = notes.FindIndex(n => n.Id == updated.Id);
        if (idx < 0) return;

        notes[idx] = updated;
        if (idx == pageIndex) UpdateTitle();
    }

    public void NotifyDeleted(int deletedId)
    {
        var idx = notes.FindIndex(n => n.Id == deletedId);
        if (idx < 0) return;

        notes.RemoveAt(idx);
        if (notes.Count == 0) { IsOpen = false; return; }

        pageIndex = Math.Min(pageIndex, notes.Count - 1);
        UpdateTitle();
    }

    private protected override UiScope PushFrameStyle() => Styles.ChartWindowTheme();

    protected override void DrawContent()
    {
        if (notes.Count == 0) { IsOpen = false; return; }
        if (pageIndex >= notes.Count) pageIndex = notes.Count - 1;

        var note        = notes[pageIndex];
        var hasMultiple  = notes.Count > 1;

        if (hasMultiple)
        {
            // Separator above the paging row (like NotesWindow's edit panel), with room below so buttons aren't flush with the edge.
            var footerH = ImGui.GetStyle().ItemSpacing.Y * 2 + 1f + ImGui.GetFrameHeightWithSpacing() + 6f;
            ImGui.BeginChild("##notepreviewcontent", new Vector2(0, ImGui.GetContentRegionAvail().Y - footerH));
            DrawContent(note);
            ImGui.EndChild();

            ImGui.Spacing();
            ImGui.Separator();
            ImGui.Spacing();

            DrawPagingFooter();
        }
        else
        {
            DrawContent(note);
        }

        if (hasMultiple && ImGui.IsWindowFocused(ImGuiFocusedFlags.RootAndChildWindows))
        {
            if (ImGui.IsKeyPressed(ImGuiKey.LeftArrow))  PrevPage();
            if (ImGui.IsKeyPressed(ImGuiKey.RightArrow)) NextPage();
        }
    }

    private static void DrawContent(NoteRecord note)
    {
        ImGui.PushTextWrapPos(0f);
        ImGui.TextUnformatted(note.Content);
        ImGui.PopTextWrapPos();
    }

    private void DrawPagingFooter()
    {
        var pageText  = $"{pageIndex + 1} / {notes.Count}";
        var pageTextW = ImGui.CalcTextSize(pageText).X;
        var rowW      = ImGui.GetFrameHeight() * 2 + pageTextW + ImGui.GetStyle().ItemSpacing.X * 2;
        Ui.CenterCursorForWidth(rowW);

        using (Styles.GoldButton())
        {
            if (Widgets.IconButton("##noteprev", FontAwesomeIcon.ChevronLeft, new Vector2(ImGui.GetFrameHeight()))) PrevPage();
        }

        ImGui.SameLine();
        ImGui.AlignTextToFramePadding();
        ImGui.TextUnformatted(pageText);

        ImGui.SameLine();
        using (Styles.GoldButton())
        {
            if (Widgets.IconButton("##notenext", FontAwesomeIcon.ChevronRight, new Vector2(ImGui.GetFrameHeight()))) NextPage();
        }
    }

    private void PrevPage()
    {
        pageIndex = pageIndex == 0 ? notes.Count - 1 : pageIndex - 1;
        UpdateTitle();
    }

    private void NextPage()
    {
        pageIndex = (pageIndex + 1) % notes.Count;
        UpdateTitle();
    }
}
