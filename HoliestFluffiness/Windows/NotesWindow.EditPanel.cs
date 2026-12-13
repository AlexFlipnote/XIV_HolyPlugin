using System;
using System.Numerics;
using Dalamud.Bindings.ImGui;
using Dalamud.Interface.Utility.Raii;

namespace HoliestFluffiness.Windows;

public sealed partial class NotesWindow
{
    // ── Attached edit panel ───────────────────────────────────────────────────

    private void DrawAttachedEditPanel() => Widgets.AttachedPanel("##notesEditPanel", 320, DrawEditPanelContent, themedFrames: true);

    private void DrawEditPanelContent()
    {
        DrawEditHeader();

        ImGui.SetNextItemWidth(-1);
        dirty |= ImGui.InputText("##notetitle", ref editTitle, 128);
        ImGui.Spacing();

        // Only the bottom action row is left below the content box, so this reserve is exact.
        var footerH  = ImGui.GetFrameHeightWithSpacing();
        var contentH = Math.Max(80f, ImGui.GetContentRegionAvail().Y - footerH);
        dirty |= ImGui.InputTextMultiline("##notecontent", ref editContent, 4000, new Vector2(-1, contentH));

        DrawBottomRow();
    }

    // Title left, duty button pinned top-right.
    private void DrawEditHeader()
    {
        ImGui.AlignTextToFramePadding();
        Ui.GoldText(isDraft ? "Create Note" : "Edit Note");

        var dutyLabel = editDutyId is int boundId ? DutyName(boundId) : "General note";
        var dutyBtnW  = ImGui.CalcTextSize(dutyLabel).X + ImGui.GetStyle().FramePadding.X * 2;

        ImGui.SameLine();
        var avail = ImGui.GetContentRegionAvail().X;
        if (avail > dutyBtnW)
            ImGui.SetCursorPosX(ImGui.GetCursorPosX() + avail - dutyBtnW);

        using (Styles.GoldButton())
        {
            if (ImGui.Button($"{dutyLabel}##dutypicker", new Vector2(dutyBtnW, 0)))
            {
                dutyPickerSearch = "";
                ImGui.OpenPopup("##dutypickerpopup");
            }
        }

        DrawDutyPickerPopup();

        ImGui.Separator();
        ImGui.Spacing();
    }

    private void DrawBottomRow()
    {
        const float saveW = 70f, settingsW = 80f, gap = 8f;

        using (Styles.GoldButton())
        {
            if (ImGui.Button("Save", new Vector2(saveW, 0)))
                SaveIfDirty();
        }

        ImGui.SameLine(0, gap);
        using (Styles.GreyButton())
        {
            if (ImGui.Button("Settings##notesettings", new Vector2(settingsW, 0)))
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

        var label = confirming ? "Are you sure?" : "Delete";
        var width = Math.Max(70f, ImGui.CalcTextSize(label).X + ImGui.GetStyle().FramePadding.X * 2);

        ImGui.SameLine();
        var avail = ImGui.GetContentRegionAvail().X;
        if (avail > width)
            ImGui.SetCursorPosX(ImGui.GetCursorPosX() + avail - width);

        using (ImRaii.PushColor(ImGuiCol.Button,        confirming ? Theme.ColRed : Theme.ColGrey).Push(ImGuiCol.ButtonHovered,  Theme.ColRed).Push(ImGuiCol.ButtonActive,   Theme.ColRed).Push(ImGuiCol.Text,           Theme.ColWhite))
        {
            if (ImGui.Button(label, new Vector2(width, 0)))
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

                ImGui.SetNextItemWidth(-1);
                ImGui.InputTextWithHint("##dutypickersearch", "Search duties...", ref dutyPickerSearch, 64);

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
