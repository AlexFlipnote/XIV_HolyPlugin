using System;
using System.Collections.Generic;
using Dalamud.Bindings.ImGui;
using Dalamud.Interface;

namespace HoliestFluffiness.Windows;

// Close is null for things that go away by themselves. Target is what the entry opens, several can share one. Needs says which setting has to be on first, null when it's fine.
internal sealed record GalleryEntry(string Kind, string Name, string When, Action Open,
    Func<bool>? IsOpen = null, Action? Close = null, Func<string?>? Needs = null, bool IsSample = false, object? Target = null)
{
    public int Order { get; set; }
}

// /hdebug UI tab: opens everything we can put on screen, also what normally needs a placard, a sweep or a PvP kill.
// Only there when the plugin is loaded as a dev plugin.
public sealed partial class ProcessMonitorWindow
{
    private List<GalleryEntry> gallery = [];
    // Which entry each shared window is showing, or all of its rows would turn into an X
    private readonly Dictionary<object, GalleryEntry> galleryShown = [];
    private string gallerySearch = "";
    private List<TableColumn<GalleryEntry>>? galleryColumns;

    internal void SetGallery(List<GalleryEntry> entries)
    {
        for (var i = 0; i < entries.Count; i++) entries[i].Order = i;
        gallery = entries;
    }

    // Some of the samples have no close button of their own
    private void CloseSamples()
    {
        foreach (var e in gallery)
            if (e.IsSample && e.IsOpen?.Invoke() == true) e.Close?.Invoke();
    }

    private void DrawGallery()
    {
        Ui.DimmedText("Samples are made up and change nothing. They close together with this window.");

        const string closeAll = "Close all##hfgalleryclose";
        var closeW = Widgets.ButtonWidth(closeAll);
        Widgets.SearchField("##hfgallerysearch", "Search...", ref gallerySearch,
            ImGui.GetContentRegionAvail().X - closeW - ImGui.GetStyle().ItemSpacing.X, 64);
        ImGui.SameLine();
        using (Styles.GreyButton())
        {
            if (Widgets.Button(FontAwesomeIcon.Times, closeAll))
                foreach (var e in gallery)
                    if (e.IsOpen?.Invoke() == true) e.Close?.Invoke();
        }

        galleryColumns ??=
        [
            new("Kind", 0, ImGuiTableColumnFlags.WidthFixed | ImGuiTableColumnFlags.DefaultSort, 80f, e => e.Kind, e => Ui.DimmedText(e.Kind)),
            new("Name", 1, ImGuiTableColumnFlags.WidthStretch, 1f, e => e.Name, e => Ui.GoldText(e.Name)),
            new("When it shows", 2, ImGuiTableColumnFlags.WidthStretch | ImGuiTableColumnFlags.NoSort, 1.6f, null, DrawGalleryWhen),
            new("##open", 3, ImGuiTableColumnFlags.WidthFixed | ImGuiTableColumnFlags.NoSort, 32f, null, DrawGalleryOpen),
        ];

        var filter = gallerySearch.Trim();
        ConfigTable.DrawDataTable("##hfgallery", galleryColumns, ref gallery, e => e.Order,
            e => filter.Length == 0
                || e.Name.Contains(filter, StringComparison.OrdinalIgnoreCase)
                || e.Kind.Contains(filter, StringComparison.OrdinalIgnoreCase),
            heightOverride: ScrollTableSize().Y);
    }

    private static void DrawGalleryWhen(GalleryEntry e)
    {
        if (e.Needs?.Invoke() is { } needs) Ui.ColoredText(Theme.ColWarning, $"Turn on {needs} first");
        else ImGui.TextUnformatted(e.When);
    }

    private bool IsShown(GalleryEntry e) =>
        e.IsOpen?.Invoke() == true && (e.Target == null || !galleryShown.TryGetValue(e.Target, out var shown) || shown == e);

    private void DrawGalleryOpen(GalleryEntry e)
    {
        if (e.Needs?.Invoke() != null) return;

        var id = $"hfgallery{e.Order}";
        if (e.Close != null && IsShown(e))
        {
            if (Widgets.RowIcon(id, FontAwesomeIcon.Times, "Close", Theme.ColRed)) e.Close();
        }
        else if (Widgets.RowIcon(id, e.Close == null ? FontAwesomeIcon.Play : FontAwesomeIcon.Eye, "Show"))
        {
            e.Open();
            if (e.Target != null) galleryShown[e.Target] = e;
        }
    }
}
