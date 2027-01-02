using System;
using System.Collections.Generic;
using System.Numerics;
using Dalamud.Bindings.ImGui;
using Dalamud.Interface;
using Dalamud.Interface.Utility.Raii;

namespace HoliestFluffiness.Windows;

// Feature rows: one line per feature with its switch, and the options folded away underneath
public partial class ConfigWindow
{
    private enum FeatureFilter { All, On, Off }

    private const float FeatureInset  = 8f;  // same as SectionRow
    private const float FeatureIndent = 28f; // lines the options up with the title

    private readonly HashSet<string> openFeatures = [];
    private readonly Dictionary<string, float> featureHeights = [];
    private readonly Dictionary<(ConfigSection Section, string Key), string> featureOfSetting = [];
    private readonly Dictionary<ConfigSection, int> featuresOn = [];

    private FeatureFilter featureFilter;
    private bool filterable; // only pages that show the filter, or rows vanish with no way to get them back
    private bool indexing; // the hidden search pass, which has to see every option
    private string? currentFeature;
    private float featureTop;
    private int rowsSeen, rowsShown, rowsOn;

    // Right edge for wrapped text inside an open row, 0 outside of one
    private static float featureRight;

    // A feature with a switch. Draw its options and call EndFeature when this returns true.
    private bool BeginFeature(string label, bool on, Action<bool> set, string desc, bool available = true) =>
        FeatureRow(ExtractKey(label) ?? label, ExtractTitle(label) ?? label, desc, on, set, null, true, available);

    // Just the switch, nothing to unfold
    private void Feature(string label, bool on, Action<bool> set, string desc, bool available = true) =>
        FeatureRow(ExtractKey(label) ?? label, ExtractTitle(label) ?? label, desc, on, set, null, false, available);

    // Settings that belong together but have no main switch, so the row counts what's on instead
    private bool BeginFeatureGroup(string title, string desc, params bool[] options)
    {
        var on = 0;
        foreach (var option in options)
            if (option) on++;
        return FeatureRow(SearchIndex.SubsectionKeyPrefix + title, title, desc, on > 0, null, $"{on} of {options.Length} on", true, true);
    }

    private bool FeatureRow(string key, string title, string desc, bool on, Action<bool>? set, string? count, bool hasOptions, bool available)
    {
        rowsSeen++;
        if (on) rowsOn++;
        if (!indexing && filterable && featureFilter != FeatureFilter.All && on != (featureFilter == FeatureFilter.On)) return false;
        rowsShown++;

        var open   = hasOptions && (indexing || openFeatures.Contains(key));
        var lineH  = ImGui.GetTextLineHeight();
        var height = lineH * 2f + 14f;
        var startX = ImGui.GetCursorScreenPos().X;
        var min    = ImGui.GetCursorScreenPos() + new Vector2(FeatureInset, 0);
        var width  = MathF.Max(80f, ImGui.GetContentRegionAvail().X - FeatureInset * 2f);
        var max    = min + new Vector2(width, height);
        var right  = count != null ? ImGui.CalcTextSize(count).X : Widgets.SwitchSize.X;
        var dl     = ImGui.GetWindowDrawList();

        ImGui.SetCursorScreenPos(min);
        ImGui.BeginGroup();

        // The switch sits beside the button, not on top of it, or the two fight over the click
        bool clicked;
        using (ImRaii.PushColor(ImGuiCol.Button, Vector4.Zero).Push(ImGuiCol.ButtonHovered, Vector4.Zero).Push(ImGuiCol.ButtonActive, Vector4.Zero))
            clicked = ImGui.Button($"##feature_{key}", new Vector2(width - right - 20f, height));
        var hovered = ImGui.IsItemHovered();

        dl.AddRectFilled(min, max, ImGui.GetColorU32(Theme.Fade(hovered ? Theme.ColCardHov : Theme.ColCard)), UiConst.Rounding,
            open ? ImDrawFlags.RoundCornersTop : ImDrawFlags.RoundCornersAll);
        if (hasOptions)
            Widgets.Icon(dl, open ? FontAwesomeIcon.ChevronDown : FontAwesomeIcon.ChevronRight,
                new Vector2(min.X + 16f, min.Y + height / 2f), Theme.ColWhiteDim, 0.75f);

        var textX = min.X + FeatureIndent + FeatureInset;
        var room  = max.X - right - 20f - textX;
        var line  = Widgets.Ellipsize(desc, room);
        dl.AddText(new Vector2(textX, min.Y + 6f), ImGui.GetColorU32(Theme.ColWhite), Widgets.Ellipsize(title, room));
        dl.AddText(new Vector2(textX, min.Y + 8f + lineH), ImGui.GetColorU32(Theme.ColWhiteDim), line);
        var cut = !ReferenceEquals(line, desc);

        if (set != null)
        {
            ImGui.SetCursorScreenPos(new Vector2(max.X - right - 10f, min.Y + (height - Widgets.SwitchSize.Y) / 2f));
            using (ImRaii.Disabled(!available))
            {
                // Without options the whole row works as the switch
                if (Widgets.Switch($"##switch_{key}", on) || (clicked && !hasOptions && available))
                {
                    set(!on);
                    configuration.Save();
                }
            }
        }
        else if (count != null)
        {
            dl.AddText(new Vector2(max.X - right - 10f, min.Y + (height - lineH) / 2f), ImGui.GetColorU32(Theme.ColWhiteDim), count);
        }

        ImGui.SetCursorScreenPos(min);
        ImGui.Dummy(new Vector2(width, height)); // so the group is the whole row, not just its button
        ImGui.EndGroup();
        currentFeature = key;
        Anchor(key, title, desc, set == null ? SearchEntryKind.Subsection : SearchEntryKind.Setting);

        if (hovered && cut && !open) Widgets.WrappedTooltip(desc);
        if (clicked && hasOptions && !openFeatures.Remove(key)) openFeatures.Add(key);

        if (!open)
        {
            currentFeature = null;
            return false;
        }

        // Last frame's height, since the background has to be drawn before what goes on it
        if (featureHeights.TryGetValue(key, out var bodyH))
            dl.AddRectFilled(new Vector2(min.X, max.Y), new Vector2(max.X, max.Y + bodyH),
                ImGui.GetColorU32(Theme.Fade(Theme.ColWell)), UiConst.Rounding, ImDrawFlags.RoundCornersBottom);

        featureTop   = max.Y;
        featureRight = max.X - 10f;
        ImGui.SetCursorScreenPos(new Vector2(startX, max.Y));
        ImGui.Dummy(new Vector2(0, 2));
        ImGui.Indent(FeatureIndent);
        if (cut)
        {
            SectionRow();
            DimWrapped(desc);
        }
        return true;
    }

    private void EndFeature()
    {
        ImGui.Unindent(FeatureIndent);
        ImGui.Dummy(new Vector2(0, 2));
        if (!indexing) featureHeights[currentFeature!] = ImGui.GetItemRectMax().Y - featureTop;
        currentFeature = null;
        featureRight   = 0f;
    }

    // Keeps wrapped text inside the open row
    private static void DimWrapped(string text)
    {
        var inRow = featureRight > 0f;
        if (inRow) ImGui.PushTextWrapPos(featureRight - ImGui.GetWindowPos().X + ImGui.GetScrollX());
        Ui.DimmedTextWrapped(text);
        if (inRow) ImGui.PopTextWrapPos();
    }

    // All / On / Off, pushed to the right end of the title line
    private void DrawFeatureFilter()
    {
        var padX  = ImGui.GetStyle().FramePadding.X;
        var names = Enum.GetNames<FeatureFilter>();
        var width = 0f;
        foreach (var name in names) width += ImGui.CalcTextSize(name).X + padX * 2f + 8f;

        ImGui.SameLine();
        var x = ImGui.GetCursorPosX() + ImGui.GetContentRegionAvail().X - width - FeatureInset;
        if (x < ImGui.GetCursorPosX()) ImGui.NewLine(); // too narrow to share the line
        else ImGui.SetCursorPosX(x);

        using var spacing = ImRaii.PushStyle(ImGuiStyleVar.ItemSpacing, new Vector2(2f, ImGui.GetStyle().ItemSpacing.Y));
        for (var i = 0; i < names.Length; i++)
        {
            if (i > 0) ImGui.SameLine();
            var selected = (int)featureFilter == i;
            using (selected ? ButtonStyle() : Styles.GreyButton())
            {
                if (ImGui.Button($"{names[i]}##featurefilter", new Vector2(ImGui.CalcTextSize(names[i]).X + padX * 2f + 6f, 0)))
                    featureFilter = (FeatureFilter)i;
            }
        }
    }
}
