using System;
using System.Numerics;
using Dalamud.Bindings.ImGui;
using Dalamud.Interface;
using Dalamud.Interface.Utility.Raii;

namespace HoliestFluffiness.Windows;

public sealed partial class NotesWindow
{
    // ── Attached edit panel ───────────────────────────────────────────────────

    private void DrawAttachedEditPanel() => Widgets.AttachedPanel("##notesEditPanel", 320, DrawEditPanelContent);

    private void DrawEditPanelContent()
    {
        DrawEditHeader();

        ImGui.SetNextItemWidth(-1);
        using (Styles.SearchInput())
            dirty |= ImGui.InputText("##notetitle", ref editTitle, 128);
        ImGui.Spacing();

        // Only the bottom action row is left below the content box, so this reserve is exact.
        var footerH  = ImGui.GetFrameHeightWithSpacing();
        var contentH = Math.Max(80f, ImGui.GetContentRegionAvail().Y - footerH);
        using (Styles.SearchInput())
            dirty |= ImGui.InputTextMultiline("##notecontent", ref editContent, 4000, new Vector2(-1, contentH));

        DrawBottomRow();
    }

    // Title left, duty button pinned top-right.
    private void DrawEditHeader()
    {
        Ui.Title(isDraft ? "Create Note" : "Edit Note");

        var dutyLabel = editDutyId is int boundId ? DutyName(boundId) : "General note";
        var dutyBtnW  = Widgets.ButtonWidth(dutyLabel);

        ImGui.SameLine();
        var avail = ImGui.GetContentRegionAvail().X;
        if (avail > dutyBtnW)
            ImGui.SetCursorPosX(ImGui.GetCursorPosX() + avail - dutyBtnW);

        using (Styles.GoldButton())
        {
            if (Widgets.Button(FontAwesomeIcon.MapMarkerAlt, $"{dutyLabel}##dutypicker", dutyBtnW))
            {
                dutyPickerSearch = "";
                ImGui.OpenPopup("##dutypickerpopup");
            }
        }

        DrawDutyPickerPopup();
        ImGui.Spacing();
    }

    private void DrawBottomRow()
    {
        const float gap = 8f;

        using (Styles.PrimaryButton())
        {
            if (Widgets.Button(FontAwesomeIcon.Save, "Save"))
                SaveIfDirty();
        }

        ImGui.SameLine(0, gap);
        using (Styles.GreyButton())
        {
            if (Widgets.Button(FontAwesomeIcon.Cog, "Settings##notesettings"))
                ImGui.OpenPopup("##notesettingspopup");
        }
        DrawSettingsPopup();

        DrawDeleteButton();
    }

    // Two-click delete: the label becomes "Are you sure?" for 4 seconds, then reverts.
    private void DrawDeleteButton()
    {
        // A draft has nothing saved; skip the confirm.
        var confirming = !isDraft && deleteConfirmExpiresAt is double expires && ImGui.GetTime() < expires;
        if (deleteConfirmExpiresAt.HasValue && !confirming) deleteConfirmExpiresAt = null;

        var label = confirming ? "Are you sure?##notedelete" : "Delete##notedelete";
        var width = Widgets.ButtonWidth(label);

        ImGui.SameLine();
        var avail = ImGui.GetContentRegionAvail().X;
        if (avail > width)
            ImGui.SetCursorPosX(ImGui.GetCursorPosX() + avail - width);

        using (ImRaii.PushColor(ImGuiCol.Button,        confirming ? Theme.ColRed : Theme.ColGrey).Push(ImGuiCol.ButtonHovered,  Theme.ColRed).Push(ImGuiCol.ButtonActive,   Theme.ColRed).Push(ImGuiCol.Text,           Theme.ColWhite))
        {
            if (Widgets.Button(FontAwesomeIcon.Trash, label, width))
            {
                if (isDraft || confirming) { deleteConfirmExpiresAt = null; DeleteSelected(); }
                else deleteConfirmExpiresAt = ImGui.GetTime() + 4.0;
            }
        }
    }

    // These live behind popups (Settings, duty picker) rather than an explicit Save, so every
    // change here commits immediately instead of waiting for the bottom Save button.
    private void DrawSettingsPopup()
    {
        using (Styles.GoldCombo())
        {
            if (ImGui.BeginPopup("##notesettingspopup"))
            {
                bool changed;
                using (Styles.GoldCheckbox())
                {
                    var popoutLabel = editDutyId != null ? "Popout on duty##enabled" : "Popout on login##enabled";
                    changed  = ImGui.Checkbox(popoutLabel, ref editEnabled);
                    changed |= ImGui.Checkbox("Global note##global", ref editIsGlobal);
                    changed |= ImGui.Checkbox("Pinned note##pinned", ref editPinned);

                    // Always visible so it's discoverable, just disabled until there's a duty to hide for
                    ImGui.BeginDisabled(editDutyId == null);
                    changed |= ImGui.Checkbox("Hide on combat, remind on wipe##hideoncombat", ref editHideOnCombat);
                    ImGui.EndDisabled();
                }

                if (changed) { dirty = true; SaveIfDirty(); }

                ImGui.EndPopup();
            }
        }
    }

    private void DrawDutyPickerPopup()
    {
        ImGui.SetNextWindowSize(new Vector2(260, 300), ImGuiCond.Appearing);
        using (Styles.GoldCombo())
        {
            if (ImGui.BeginPopup("##dutypickerpopup"))
            {
                if (ImGui.Selectable("No duty (General note)"))
                {
                    editDutyId       = null;
                    editHideOnCombat = false;
                    dirty            = true;
                    SaveIfDirty();
                    ImGui.CloseCurrentPopup();
                }
                ImGui.Separator();

                if (notesHandler.IsInDuty && notesHandler.CurrentDutyId is int currentDuty)
                {
                    if (ImGui.Selectable($"Use current duty ({DutyName(currentDuty)})"))
                    {
                        editDutyId = currentDuty;
                        dirty      = true;
                        SaveIfDirty();
                        ImGui.CloseCurrentPopup();
                    }
                    ImGui.Separator();
                }

                Widgets.SearchField("##dutypickersearch", "Search duties...", ref dutyPickerSearch, -1f);

                ImGui.BeginChild("##dutypickerlist", new Vector2(0, 220));
                foreach (var duty in GetAllDuties())
                {
                    if (!string.IsNullOrEmpty(dutyPickerSearch) &&
                        !duty.Name.Contains(dutyPickerSearch, StringComparison.OrdinalIgnoreCase))
                        continue;

                    if (ImGui.Selectable($"{duty.Name}##duty{duty.Id}"))
                    {
                        editDutyId = (int)duty.Id;
                        dirty      = true;
                        dutyNameCache[(int)duty.Id] = duty.Name;
                        SaveIfDirty();
                        ImGui.CloseCurrentPopup();
                    }
                }
                ImGui.EndChild();

                ImGui.EndPopup();
            }
        }
    }
}
