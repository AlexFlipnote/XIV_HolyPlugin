using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using Dalamud.Bindings.ImGui;
using Dalamud.Interface.Utility.Raii;

namespace HoliestFluffiness.Windows;

public partial class ConfigWindow
{
    // ── Search results ────────────────────────────────────────────────────────

    private void DrawSearchResults()
    {
        var query   = searchQuery.Trim();
        var showAll = query.Length == 0;
        var hidden  = OptInSections.Where(IsSectionHidden).Aggregate(0, (mask, s) => mask | 1 << (int)s);

        if (query != cachedSearchQuery || SearchIndex.Version != cachedSearchVersion || hidden != cachedSearchHidden)
        {
            cachedSearchQuery       = query;
            cachedSearchVersion     = SearchIndex.Version;
            cachedSearchHidden      = hidden;

            var visible = VisibleSettings();
            cachedSearchMatches = (showAll ? visible : visible.Where(e => Matches(e, query))).ToList();
        }
        var matches = cachedSearchMatches;

        ImGui.Dummy(new Vector2(0, 6));
        ImGui.SetCursorPosX(ImGui.GetCursorPosX() + 8f);
        using (ImRaii.PushColor(ImGuiCol.Text, Theme.ColGold, Theme.UseCustom))
        using (titleFont?.Push())
            ImGui.TextUnformatted(showAll ? $"Everything ({matches.Count})" : $"Search results ({matches.Count})");
        ImGui.Dummy(new Vector2(0, 4));

        if (matches.Count == 0)
        {
            SectionRow();
            Ui.DimmedText("Nothing matches your search.");
            return;
        }

        foreach (var entry in matches)
            DrawSearchResultRow(entry);
    }

    // Hidden sidebar entries stay out, or clicking one bounces to its toggle's page.
    // Kind first, so "database" leads with the section, then its groups, then its settings.
    public IEnumerable<SettingEntry> VisibleSettings() => SearchIndex.Entries
        .Where(e => !IsSectionHidden(e.Section))
        .OrderBy(e => e.Kind)
        .ThenBy(e => e.Section)
        .ThenBy(e => e.Title, StringComparer.OrdinalIgnoreCase);

    // For outside our own search, where nothing else says it's a setting
    public static string LabelFor(SettingEntry entry) => entry.Kind == SearchEntryKind.Section
        ? $"{entry.Title} settings"
        : $"{entry.Title} ({SearchIndex.DisplayName(entry.Section)} settings)";

    public void OpenSetting(SettingEntry entry)
    {
        IsOpen = true;
        JumpTo(entry.Section, entry.Kind == SearchEntryKind.Section ? null : entry.Key);
    }

    // Every term must appear somewhere in the entry, so word order does not matter ("taskbar flash"
    // finds "Flash taskbar on..."). The section name is part of the haystack, so a bare section name
    // lists everything under it.
    private static bool Matches(SettingEntry entry, string query)
    {
        var haystack = $"{entry.Title}\n{entry.Desc}\n{entry.Keywords}\n{SearchIndex.DisplayName(entry.Section)}";
        foreach (var term in query.Split(' ', StringSplitOptions.RemoveEmptyEntries))
            if (!haystack.Contains(term, StringComparison.OrdinalIgnoreCase))
                return false;
        return true;
    }

    private void DrawSearchResultRow(SettingEntry entry)
    {
        SectionRow();
        var lineH   = ImGui.GetTextLineHeight();
        var clicked = Widgets.Card($"##searchres_{entry.Section}_{entry.Key}", entry.Desc != null ? lineH * 2f + 14f : lineH + 12f,
            false, out var min, out var max);
        if (!ImGui.IsItemVisible()) return;
        var hovered = ImGui.IsItemHovered();

        var where = entry.Kind switch
        {
            SearchEntryKind.Section => "Page",
            SearchEntryKind.Setting when featureOfSetting.TryGetValue((entry.Section, entry.Key), out var feature)
                && feature != entry.Key && FeatureTitle(entry.Section, feature) is { } parent
                => $"{SearchIndex.DisplayName(entry.Section)} > {parent}",
            _ => SearchIndex.DisplayName(entry.Section),
        };

        var dl     = ImGui.GetWindowDrawList();
        var textX  = min.X + FeatureIndent + FeatureInset;
        var whereX = max.X - ImGui.CalcTextSize(where).X - 10f;
        Widgets.Icon(dl, SectionIcon(entry.Section), new Vector2(min.X + 18f, (min.Y + max.Y) / 2f),
            entry.Kind == SearchEntryKind.Section ? Theme.ColGold : Theme.ColWhiteDim, 0.9f);
        dl.AddText(new Vector2(textX, min.Y + 6f), ImGui.GetColorU32(Theme.ColWhite), Widgets.Ellipsize(entry.Title, whereX - 12f - textX));
        dl.AddText(new Vector2(whereX, min.Y + 6f), ImGui.GetColorU32(Theme.ColWhiteDim), where);

        if (entry.Desc != null)
        {
            var line = Widgets.Ellipsize(entry.Desc, max.X - 10f - textX);
            dl.AddText(new Vector2(textX, min.Y + 8f + lineH), ImGui.GetColorU32(Theme.ColWhiteDim), line);
            if (hovered && !ReferenceEquals(line, entry.Desc)) Widgets.WrappedTooltip(entry.Desc);
        }

        if (clicked)
            JumpTo(entry.Section, entry.Kind == SearchEntryKind.Section ? null : entry.Key);
    }

    private static string? FeatureTitle(ConfigSection section, string key)
    {
        foreach (var entry in SearchIndex.Entries)
            if (entry.Section == section && entry.Key == key) return entry.Title;
        return null;
    }

    // ── Search anchoring ──────────────────────────────────────────────────────
    // Every searchable control calls Anchor(key, title, desc) after drawing itself: it registers into
    // SearchIndex and, after a result click, scrolls to the key and flashes a highlight rect.

    private static string? ExtractKey(string label)
    {
        var idx = label.IndexOf("##", StringComparison.Ordinal);
        return idx >= 0 ? label[(idx + 2)..] : null;
    }

    // Null when the label has no visible text before "##", so it is not a standalone result
    private static string? ExtractTitle(string label)
    {
        var idx = label.IndexOf("##", StringComparison.Ordinal);
        var title = idx >= 0 ? label[..idx] : label;
        return title.Length > 0 ? title : null;
    }

    private void Anchor(string? key, string? title = null, string? desc = null,
        SearchEntryKind kind = SearchEntryKind.Setting)
    {
        if (key == null) return;

        if (title != null)
        {
            SearchIndex.Register(currentDrawSection, key, title, desc, kind);
            if (currentFeature != null) featureOfSetting[(currentDrawSection, key)] = currentFeature;
        }
        if (indexing) return; // or the hidden pass eats the jump

        var min = ImGui.GetItemRectMin();
        var max = ImGui.GetItemRectMax();

        if (pendingJumpKey == key)
        {
            // SetScrollHereY no-ops until the scroll range settles, which takes a frame or two
            ImGui.SetScrollHereY(0.3f);
            if (--pendingJumpFramesLeft <= 0)
                pendingJumpKey = null;
        }

        if (flashKey != key) return;

        var remaining = flashEndTime - ImGui.GetTime();
        if (remaining <= 0)
        {
            flashKey = null;
            return;
        }

        var alpha = (float)Math.Clamp(remaining / FlashSeconds, 0, 1);
        OverlayDraw.DrawHighlightRect(ImGui.GetWindowDrawList(), min - new Vector2(4, 4), max + new Vector2(4, 4),
            4f, Theme.ColGold with { W = alpha }, pulse: false);
    }

    private void ConfigSliderInt(string label, int current, int min, int max, Action<int> setter,
        float width = 220, string? hint = null, Action? onChange = null, bool padding = true, string? desc = null)
    {
        if (padding) SectionRow();
        ImGui.BeginGroup();
        ImGui.SetNextItemWidth(width);
        using (InputStyle())
        {
            if (ImGui.SliderInt(label, ref current, min, max))
            {
                setter(current);
                onChange?.Invoke();
            }
            if (ImGui.IsItemDeactivatedAfterEdit()) configuration.Save();
        }
        if (hint != null) { ImGui.SameLine(); Ui.DimmedText(hint); }
        ImGui.EndGroup();
        Anchor(ExtractKey(label), ExtractTitle(label), desc);
    }

    private void ConfigSliderFloat(string label, float current, float min, float max, Action<float> setter,
        float width = 220, string? format = null, string? hint = null, string? desc = null)
    {
        SectionRow();
        ImGui.BeginGroup();
        ImGui.SetNextItemWidth(width);
        using (InputStyle())
        {
            bool changed = format != null
                ? ImGui.SliderFloat(label, ref current, min, max, format)
                : ImGui.SliderFloat(label, ref current, min, max);
            if (changed) setter(current);
            if (ImGui.IsItemDeactivatedAfterEdit()) configuration.Save();
        }
        if (hint != null) { ImGui.SameLine(); Ui.DimmedText(hint); }
        ImGui.EndGroup();
        Anchor(ExtractKey(label), ExtractTitle(label), desc);
    }

    private const float NestedIndent = 12f;

    private void SubsectionLabel(string label, string? desc = null) => GroupLabel(label, desc, Theme.ColGold, 8);

    // A group inside a subsection, indent what's under it by NestedIndent
    private void NestedLabel(string label, string? desc = null)
    {
        ImGui.Indent(NestedIndent);
        GroupLabel(label, desc, Theme.ColWhite, 4);
        ImGui.Unindent(NestedIndent);
    }

    private void GroupLabel(string label, string? desc, Vector4 colour, float gap)
    {
        ImGui.Dummy(new Vector2(0, gap));
        SectionRow();
        ImGui.BeginGroup();
        Ui.ColoredText(Styles.Themed(colour, ImGuiCol.Text), label);
        if (desc != null)
        {
            DimWrapped(desc);
        }
        ImGui.EndGroup();
        // Keyed off their own text, so no call site has to invent an anchor id
        Anchor(SearchIndex.SubsectionKeyPrefix + label, label, desc, SearchEntryKind.Subsection);
        ImGui.Dummy(new Vector2(0, 1));
    }
}
