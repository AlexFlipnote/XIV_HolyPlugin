using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using Dalamud.Bindings.ImGui;
using Dalamud.Interface.Windowing;
using HoliestFluffiness.Handlers;

namespace HoliestFluffiness.Windows;

// /hchr: shows where the logged in character's FFXIV_CHR settings folder lives, with copy and open buttons.
// With the database and "Allow copy character folder" on, it can also import its settings into another character.
public sealed class CharacterFolderWindow : Window
{
    private const float ContentWidth = 460f;
    private const float LabelWidth   = 80f;
    private const float ButtonWidth  = 110f;
    private const int   ListRows     = 6;

    private readonly Configuration configuration;
    private readonly CharacterFolderHandler handler;
    private readonly CharacterDb characterDb;

    private readonly HashSet<string> groups = [.. CharacterFolderHandler.Groups.Where(g => g.DefaultOn).Select(g => g.Id)];
    private readonly HashSet<string> targetKeys = [];
    private string search = "";

    public CharacterFolderWindow(Configuration configuration, CharacterFolderHandler handler, CharacterDb characterDb)
        : base("Character Folder##HFCharacterFolder",
               ImGuiWindowFlags.AlwaysAutoResize | ImGuiWindowFlags.NoScrollbar |
               ImGuiWindowFlags.NoSavedSettings  | ImGuiWindowFlags.NoCollapse)
    {
        this.configuration = configuration;
        this.handler       = handler;
        this.characterDb   = characterDb;
    }

    public override void PreOpenCheck() => IsOpen = handler.IsOpen;

    public override void OnClose() => handler.IsOpen = false;

    public override void PreDraw()
    {
        ImGui.SetNextWindowPos(ImGui.GetMainViewport().GetCenter(), ImGuiCond.Appearing, new Vector2(0.5f, 0.5f));
        Common.PushPopupTheme();
        ImGui.PushStyleVar(ImGuiStyleVar.WindowPadding, new Vector2(16, 12));
        ImGui.PushStyleVar(ImGuiStyleVar.FrameRounding, 4f);
    }

    public override void PostDraw()
    {
        Common.PopPopupTheme();
        ImGui.PopStyleVar(2);
    }

    public override void Draw()
    {
        var current = handler.Current;
        if (current == null)
        {
            Common.DimmedText("Log in to a character to see their settings folder.");
            ImGui.Dummy(new Vector2(ContentWidth, 0));
            return;
        }

        // The slot only comes from the database, so without it this is just the world
        var world = configuration.CharactersDbEnabled
            ? characterDb.GetAllCached().FirstOrDefault(r => r.Key == current.Key)?.WorldSlot ?? current.World
            : current.World;
        Common.GoldText($"{current.Name} @ {world}");
        ImGui.Dummy(new Vector2(0, 2));
        DrawInfo(current);

        if (!configuration.CharactersDbEnabled || !configuration.CharacterFolderCopyEnabled) return;

        ImGui.Dummy(new Vector2(ContentWidth, 4));
        ImGui.Separator();
        ImGui.Dummy(new Vector2(0, 4));
        DrawImport(current);
    }

    private void DrawInfo(CharacterFolder c)
    {
        if (ImGui.BeginTable("##hfchrinfo", 3, ImGuiTableFlags.SizingFixedFit, new Vector2(ContentWidth, 0)))
        {
            ImGui.TableSetupColumn("##label", ImGuiTableColumnFlags.WidthFixed, LabelWidth);
            ImGui.TableSetupColumn("##value", ImGuiTableColumnFlags.WidthStretch);
            ImGui.TableSetupColumn("##copy",  ImGuiTableColumnFlags.WidthFixed);

            InfoRow("Folder",     c.FolderName,           "Copy the folder name");
            InfoRow("Path",       c.Path,                 "Copy the full path");
            InfoRow("Content ID", c.ContentId.ToString(), "Copy the content id. The folder name is the same number in hex.");
            ImGui.EndTable();
        }

        ImGui.Dummy(new Vector2(0, 2));
        if (!c.Exists)
        {
            Common.RedText("This folder does not exist yet.");
            Common.DimmedText("The game makes it when this character logs out.");
            return;
        }

        Common.PushBlueButton();
        if (ImGui.Button("Open folder", new Vector2(ButtonWidth, 0)))
            handler.OpenInExplorer(c.Path);
        Common.PopBlueButton();

        var details = handler.GetDetails(c.Path);
        var saved   = details.LastSavedUtc is { } t ? $"last saved {Ago(t)}" : "no files yet";
        ImGui.SameLine();
        ImGui.AlignTextToFramePadding();
        Common.DimmedText($"{details.FileCount} files, {FormatSize(details.TotalSize)}, {saved}");
    }

    private static void InfoRow(string label, string value, string tooltip)
    {
        ImGui.TableNextRow();
        ImGui.TableSetColumnIndex(0);
        ImGui.AlignTextToFramePadding();
        Common.DimmedText(label);

        ImGui.TableSetColumnIndex(1);
        ImGui.AlignTextToFramePadding();
        var clipped = ImGui.CalcTextSize(value).X > ImGui.GetContentRegionAvail().X;
        ImGui.TextUnformatted(value);
        if (clipped && ImGui.IsItemHovered()) ImGui.SetTooltip(value);

        ImGui.TableSetColumnIndex(2);
        ImGui.PushID(label);
        Common.PushGreyButton();
        if (ImGui.Button("Copy"))
        {
            ImGui.SetClipboardText(value);
            Common.ShowToast("Copied", value, 3f);
        }
        Common.PopGreyButton();
        if (ImGui.IsItemHovered()) ImGui.SetTooltip(tooltip);
        ImGui.PopID();
    }

    private void DrawImport(CharacterFolder current)
    {
        Common.GoldText("Import settings into other characters");
        ImGui.PushTextWrapPos(ImGui.GetCursorPosX() + ContentWidth);
        Common.DimmedTextWrapped($"Copies the ticked settings from {current.Name}. Old files are backed up first.");
        ImGui.PopTextWrapPos();
        ImGui.Dummy(new Vector2(0, 4));

        if (!current.Exists) return;

        DrawGroups();
        ImGui.Dummy(new Vector2(0, 4));

        var all     = handler.GetTargets();
        var allowed = all.Where(t => Blocked(t) == null).ToList();
        targetKeys.IntersectWith(allowed.Select(t => t.Character.Key));

        DrawTargetList(all, allowed);
        ImGui.Dummy(new Vector2(0, 2));

        DrawImportButton([.. allowed.Where(t => targetKeys.Contains(t.Character.Key))]);
        ImGui.SameLine();
        Common.PushGreyButton();
        if (ImGui.Button("Open backups", new Vector2(ButtonWidth, 0)))
        {
            System.IO.Directory.CreateDirectory(handler.BackupRoot);
            handler.OpenInExplorer(handler.BackupRoot);
        }
        Common.PopGreyButton();
        if (ImGui.IsItemHovered())
            ImGui.SetTooltip("Old files from each import, the newest 10 per character.");

        if (handler.LastResult is { } result)
        {
            ImGui.SameLine();
            ImGui.AlignTextToFramePadding();
            if (handler.LastResultFailed) Common.RedText(result);
            else Common.GreenText(result);
        }
    }

    private void DrawGroups()
    {
        if (!ImGui.BeginTable("##hfchrgroups", 2, ImGuiTableFlags.SizingStretchSame, new Vector2(ContentWidth, 0)))
            return;

        Common.PushGoldCheckbox();
        foreach (var g in CharacterFolderHandler.Groups)
        {
            ImGui.TableNextColumn();
            var on = groups.Contains(g.Id);
            if (ImGui.Checkbox($"{g.Label}##hfchrg{g.Id}", ref on))
            {
                if (on) groups.Add(g.Id);
                else groups.Remove(g.Id);
            }
            if (ImGui.IsItemHovered()) ImGui.SetTooltip(g.Tooltip);
        }
        Common.PopGoldCheckbox();
        ImGui.EndTable();
    }

    private static string Label(CharacterRecord r) => $"{r.Name} @ {r.WorldSlot}";

    // Why a character can't be imported into, or null when it can
    private static string? Blocked(ImportTarget t) =>
        t.Folder == null ? "Its folder is not known yet. Open the character select screen once to pick it up."
        : !t.Folder.Exists ? "No settings folder yet. Log in and out with this character once on this PC first."
        : null;

    private bool Matches(CharacterRecord r) =>
        search.Length == 0 ||
        r.Name.Contains(search, StringComparison.OrdinalIgnoreCase) ||
        r.WorldSlot.Contains(search, StringComparison.OrdinalIgnoreCase);

    // Search box and list stay on screen, so typing filters straight away. Clicking a row toggles it.
    private void DrawTargetList(IReadOnlyList<ImportTarget> all, List<ImportTarget> allowed)
    {
        var style = ImGui.GetStyle();
        var allW  = ImGui.CalcTextSize("All").X  + style.FramePadding.X * 2;
        var noneW = ImGui.CalcTextSize("None").X + style.FramePadding.X * 2;

        ImGui.SetNextItemWidth(ContentWidth - allW - noneW - style.ItemSpacing.X * 2);
        Common.PushSearchInput();
        ImGui.InputTextWithHint("##hfchrsearch", "Search name or world...", ref search, 64);
        Common.PopSearchInput();

        Common.PushGreyButton();
        ImGui.SameLine();
        if (ImGui.Button("All##hfchrall"))
            foreach (var t in allowed.Where(t => Matches(t.Character))) targetKeys.Add(t.Character.Key);
        if (ImGui.IsItemHovered()) ImGui.SetTooltip("Select every character in the list");
        ImGui.SameLine();
        if (ImGui.Button("None##hfchrnone")) targetKeys.Clear();
        Common.PopGreyButton();

        var rowH = ImGui.GetTextLineHeightWithSpacing();
        ImGui.BeginChild("##hfchrtargets", new Vector2(ContentWidth, rowH * ListRows + ImGui.GetStyle().WindowPadding.Y * 2), true);

        var shown = 0;
        foreach (var t in all)
        {
            var r = t.Character;
            if (!Matches(r)) continue;

            shown++;
            var blocked = Blocked(t);
            ImGui.BeginDisabled(blocked != null);
            var on = targetKeys.Contains(r.Key);
            if (ImGui.Selectable($"{Label(r)}##hfchrt{r.Key}", on) && !targetKeys.Remove(r.Key))
                targetKeys.Add(r.Key);
            ImGui.EndDisabled();
            if (blocked != null && ImGui.IsItemHovered(ImGuiHoveredFlags.AllowWhenDisabled))
                ImGui.SetTooltip(blocked);
        }
        if (shown == 0) Common.DimmedText(all.Count == 0 ? "No other characters in the database." : "No matches.");

        ImGui.EndChild();
    }

    private void DrawImportButton(List<ImportTarget> targets)
    {
        var chosen = CharacterFolderHandler.Groups.Where(g => groups.Contains(g.Id)).ToList();
        var ready  = targets.Count > 0 && chosen.Count > 0 && !handler.Busy;
        var label  = handler.Busy ? "Importing..." : targets.Count > 1 ? $"Import ({targets.Count})" : "Import";

        ImGui.BeginDisabled(!ready);
        Common.PushGoldButton();
        if (ImGui.Button($"{label}##hfchrimport", new Vector2(ButtonWidth, 0)))
            handler.Import([.. targets.Select(t => t.Folder!)], chosen);
        Common.PopGoldButton();
        ImGui.EndDisabled();
        if (ImGui.IsItemHovered(ImGuiHoveredFlags.AllowWhenDisabled))
        {
            ImGui.SetTooltip(targets.Count == 0 ? "Click characters in the list to pick them first."
                : chosen.Count == 0 ? "Tick at least one setting to import."
                : targets.Count == 1 ? $"Overwrite {targets[0].Character.Name}'s settings with these. A backup is made first."
                : $"Overwrite the settings of {targets.Count} characters with these. A backup is made first.");
        }
    }

    private static string FormatSize(long bytes) =>
        bytes >= 1024 * 1024 ? $"{bytes / 1024d / 1024d:0.0} MB"
        : bytes >= 1024 ? $"{bytes / 1024d:0.#} KB"
        : $"{bytes} B";

    private static string Ago(DateTime utc)
    {
        var span = DateTime.UtcNow - utc;
        if (span.TotalMinutes < 1) return "just now";
        if (span.TotalHours   < 1) return $"{(int)span.TotalMinutes}m ago";
        if (span.TotalDays    < 1) return $"{(int)span.TotalHours}h ago";
        if (span.TotalDays    < 60) return $"{(int)span.TotalDays}d ago";
        return utc.ToLocalTime().ToString("yyyy-MM-dd");
    }
}
