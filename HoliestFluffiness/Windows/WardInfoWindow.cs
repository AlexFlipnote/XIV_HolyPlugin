using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using System.Text.RegularExpressions;
using Dalamud.Bindings.ImGui;
using Dalamud.Interface.Utility.Raii;
using Dalamud.Plugin.Services;
using FFXIVClientStructs.FFXIV.Component.GUI;
using HoliestFluffiness.Handlers;

namespace HoliestFluffiness.Windows;

// Docks to the right of the native ward menu and lists every plot captured this session (in-memory only).
// Capture is passive; Sweep and row clicks (Lifestream /li) only ever run from an explicit user action.
public sealed class WardInfoWindow : HfWindow
{
    private readonly Configuration config;
    private readonly WardInfoHandler handler;
    private readonly ApartmentSweepHandler apartmentSweep;
    private readonly IGameGui gameGui;
    private readonly IDataManager dataManager;
    private readonly Action<string> teleport;
    private readonly Func<bool> isLifestreamBusy;
    // Arms the placard walk for an address, or with null calls off one armed by an earlier click
    private readonly Action<string?> openPlacard;

    private const float WindowWidth = 430f;
    private const string NoWards = "No wards recorded yet, browse wards or press Sweep.";

    private readonly SearchBox search = new("wardinfosearch");
    // "ward 5", "w5", "plot 12" and "p12" are one term each; anything else splits on spaces and commas
    private static readonly Regex SearchTermPattern = new(
        @"(?<kind>ward|plot|w|p)\s*(?<number>[0-9]{1,3})(?![^\s,])|(?<word>[^\s,]+)", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
    private List<Func<PlotRow, bool>> searchTerms = [];
    private int searchTermsVersion = -1;
    private bool hideOwned;
    private bool showUnrestricted = true, showFcOnly = true, showPrivateOnly = true;
    private bool showMainPlots = true, showSubdivisionPlots = true;
    private bool showSmall = true, showMedium = true, showLarge = true;
    private bool standaloneOpen;
    private bool wasOpen;
    private bool docked;
    private (short WorldId, short TerritoryTypeId)? selectedDistrict;
    private bool allIndexesSelected;
    private List<PlotRow> rowsBuf = [];
    private int rowsBufVersion = -1;
    private LandIdent? rowsBufContext;
    private bool rowsBufIsAll;

    // Last clicked (teleported-to) plot, kept highlighted so it's clear which was checked last mid-sweep.
    private (short WorldId, short TerritoryTypeId, short WardNumber, int PlotIndex)? lastClickedPlot;

    // Per-ward, read from HousingWardInfo; FC/personal ward assignment isn't fixed enough to hardcode.
    private readonly record struct PlotRow(short WorldId, short TerritoryTypeId, short WardNumber, int PlotIndex, HouseInfoEntry Entry, TenantType Tenant, byte? Size);

    private const uint ColWard = 0, ColPlot = 1, ColSize = 2, ColOwner = 3, ColDistrict = 4, ColWorld = 5;

    private readonly TableColumn<PlotRow>[] columns;

    public WardInfoWindow(Configuration config, WardInfoHandler handler, ApartmentSweepHandler apartmentSweep,
        IGameGui gameGui, IDataManager dataManager, Action<string> teleport, Func<bool> isLifestreamBusy,
        Action<string?> openPlacard)
        : base("Ward Info##HFWardInfo", ImGuiWindowFlags.NoCollapse)
    {
        this.config           = config;
        this.handler          = handler;
        this.apartmentSweep   = apartmentSweep;
        this.gameGui          = gameGui;
        this.dataManager      = dataManager;
        this.teleport         = teleport;
        this.isLifestreamBusy = isLifestreamBusy;
        this.openPlacard      = openPlacard;

        columns =
        [
            new("Ward", ColWard, ImGuiTableColumnFlags.WidthFixed, 50f, r => r.WardNumber, DrawWardCell),
            new("Plot", ColPlot, ImGuiTableColumnFlags.WidthFixed, 34f, r => r.PlotIndex,  r => ImGui.TextUnformatted($"{r.PlotIndex + 1}")),
            new("Size", ColSize, ImGuiTableColumnFlags.WidthFixed, 34f, r => r.Size ?? -1, r => ImGui.TextUnformatted(SizeLabel(r.Size))),
            new("Owner/Price", ColOwner, ImGuiTableColumnFlags.WidthStretch, 1f, r => OwnerSortKey(r.Entry), DrawOwner),
            // Hidden by default; right-click a header to show.
            new("District", ColDistrict, ImGuiTableColumnFlags.WidthFixed | ImGuiTableColumnFlags.DefaultHide, 110f,
                r => DistrictName(r.TerritoryTypeId), r => ImGui.TextUnformatted(DistrictName(r.TerritoryTypeId))),
            new("World", ColWorld, ImGuiTableColumnFlags.WidthFixed | ImGuiTableColumnFlags.DefaultHide, 90f,
                r => WorldName(r.WorldId), r => ImGui.TextUnformatted(WorldName(r.WorldId))),
        ];
    }

    // /wardinfo standalone mode. Docking still wins if the native menu is open; closes only via its close button or Escape.
    public void ShowStandalone()
    {
        if (config.WardInfoWindowEnabled) standaloneOpen = true;
    }

    private protected override UiScope PushFrameStyle() => Styles.WindowTheme().PushStyle(ImGuiStyleVar.FrameRounding, UiConst.Rounding);

    protected override unsafe void BeforeBegin()
    {
        // Don't dock while busy; it would reshape the window and hide its close button mid-automation.
        var addon = GetAddon();
        docked = !IsBusy && addon != null && addon->WindowNode != null;

        Flags             = docked ? ImGuiWindowFlags.NoCollapse | ImGuiWindowFlags.NoResize : ImGuiWindowFlags.NoCollapse;
        ShowCloseButton   = !docked;
        AllowPinning      = !docked;
        AllowClickthrough = !docked;

        if (docked)
        {
            Addons.DockNextWindowRightOf(addon, WindowWidth);
        }
        else
        {
            // Appearing, so each /wardinfo open starts at the default size.
            ImGui.SetNextWindowSize(new Vector2(500, 500), ImGuiCond.Appearing);
        }
    }

    public override unsafe void PreOpenCheck()
    {
        if (!config.WardInfoWindowEnabled) standaloneOpen = false;
        var addonOpen = config.WardInfoWindowEnabled && GetAddon() != null;

        // Require a real open-to-closed transition; standaloneOpen is set before IsOpen catches up, so checking it alone would undo the open.
        if (wasOpen && !IsOpen && !addonOpen) standaloneOpen = false;

        IsOpen = addonOpen || standaloneOpen;
        wasOpen = IsOpen;
    }

    // Docked: locks to the native menu's right edge and height each frame, without close/pin chrome. Otherwise a normal window.
    // Uses WindowNode, not RootNode (invisible margin), and Addons.GetNodePosition for the full parent-chain scale.
    // Our auto-sweep-all or Lifestream is driving the character; don't dock or accept input.
    private bool IsBusy => handler.IsAutoSweeping || apartmentSweep.IsRunning || isLifestreamBusy();

    public override void Draw()
    {
        var busy = IsBusy;

        // Drawn outside the disabled block below; Cancel must stay clickable while busy.
        if (docked)
        {
            ImGui.BeginDisabled(busy);
            DrawHeader(handler.LastLandIdent);
            ImGui.EndDisabled();
            ImGui.SameLine();
            DrawDockedButtonsRightAligned();
        }
        else
        {
            var autoSweepLabel = AutoSweepButtonLabel();
            var autoSweepWidth = ImGui.CalcTextSize(autoSweepLabel.Split('#')[0]).X + ImGui.GetStyle().FramePadding.X * 2;

            ImGui.BeginDisabled(busy);
            DrawDistrictDropdown(autoSweepWidth + ImGui.GetStyle().ItemSpacing.X);
            ImGui.EndDisabled();
            ImGui.SameLine();
            DrawAutoSweepAllButtonRightAligned(autoSweepLabel);
        }

        // Disabled while busy so clicks can't fight the automation.
        ImGui.BeginDisabled(busy);
        DrawSearchRow();
        DrawToolbar();
        ImGui.EndDisabled();

        ImGui.Dummy(new Vector2(0, 4));

        using (ImRaii.Disabled(busy))
        {
            // "All indexes" only makes sense standalone; docked follows a single ward.
            var showAll = !docked && allIndexesSelected;
            var current = showAll ? null : ResolveCurrentContext();

            if (!showAll && current == null)
            {
                Ui.EmptyState("##wardinfoempty", NoWards, ImGui.GetContentRegionAvail().Y);
                return;
            }

            // Rebuild only when data or view changes; a fresh list every frame would undo the user's column sort.
            if (showAll)
            {
                if (handler.Version != rowsBufVersion || !rowsBufIsAll)
                {
                    rowsBuf = handler.GetAllPlots()
                        .Select(p => new PlotRow(p.Ward.WorldId, p.Ward.TerritoryTypeId, p.Ward.WardNumber, p.PlotIndex, p.Plot, p.Tenant,
                            HousingDistricts.PlotSize(dataManager, p.Ward.TerritoryTypeId, p.PlotIndex)))
                        .ToList();
                    rowsBufVersion = handler.Version;
                    rowsBufContext = null;
                    rowsBufIsAll   = true;
                }
            }
            else if (handler.Version != rowsBufVersion || rowsBufIsAll || rowsBufContext != current)
            {
                rowsBuf = handler.GetPlots(current!.WorldId, current.TerritoryTypeId)
                    .Select(p => new PlotRow(current.WorldId, current.TerritoryTypeId, p.Ward.WardNumber, p.PlotIndex, p.Plot, p.Tenant,
                        HousingDistricts.PlotSize(dataManager, current.TerritoryTypeId, p.PlotIndex)))
                    .ToList();
                rowsBufVersion = handler.Version;
                rowsBufContext = current;
                rowsBufIsAll   = false;
            }

            if (rowsBuf.Count == 0)
            {
                Ui.EmptyState("##wardinfoempty", NoWards, ImGui.GetContentRegionAvail().Y);
                return;
            }

            bool Filter(PlotRow r)
            {
                if (hideOwned && r.Entry.IsOwned) return false;
                if (r.Tenant == TenantType.FreeCompany) { if (!showFcOnly) return false; }
                else if (r.Tenant == TenantType.Personal) { if (!showPrivateOnly) return false; }
                else if (!showUnrestricted) return false;
                // Plot 1-30 (index 0-29) is a ward's main area, 31-60 (index 30-59) its subdivision.
                if (r.PlotIndex < 30 ? !showMainPlots : !showSubdivisionPlots) return false;
                // Unresolved size passes (fail-open, same as the tenant filter).
                if (r.Size == 0 && !showSmall) return false;
                if (r.Size == 1 && !showMedium) return false;
                if (r.Size == 2 && !showLarge) return false;
                return MatchesSearch(r);
            }

            // Same table id in both views so ImGui's persisted column visibility, order and width carry over.
            if (showAll)
                ConfigTable.DrawDataTable("##wardinfotable", columns, ref rowsBuf,
                    stableTieBreak: r => $"{r.WorldId:D5}_{r.TerritoryTypeId:D5}_{r.WardNumber:D3}_{r.PlotIndex:D3}",
                    filter: Filter);
            else
                ConfigTable.DrawDataTable("##wardinfotable", columns, ref rowsBuf,
                    stableTieBreak: r => (r.WardNumber * 100) + r.PlotIndex,
                    filter: Filter);
        }
    }

    // Docked follows the native menu's ward; standalone uses the dropdown pick, else the last-browsed ward.
    private LandIdent? ResolveCurrentContext()
    {
        if (docked) return handler.LastLandIdent;
        if (selectedDistrict is { } sel) return new LandIdent(-1, -1, sel.TerritoryTypeId, sel.WorldId);
        return handler.LastLandIdent;
    }

    // No captured count; it shares its row with the Sweep button.
    private void DrawHeader(LandIdent? current)
    {
        ImGui.AlignTextToFramePadding();
        if (current == null) Ui.DimmedText("Not browsing a residential ward yet.");
        else Ui.GoldText(DistrictLabel(current.WorldId, current.TerritoryTypeId));
    }

    // Standalone ward picker. `reserveWidth` leaves room for the Sweep-all button, which the caller draws
    // so it stays outside the disabled-while-busy block.
    private void DrawDistrictDropdown(float reserveWidth)
    {
        var districts = handler.GetCachedDistricts().ToList();
        var dropdownWidth = Math.Max(80f, ImGui.GetContentRegionAvail().X - reserveWidth);

        if (districts.Count == 0)
        {
            ImGui.AlignTextToFramePadding();
            Ui.DimmedText("Not browsing a residential ward yet.");
            return;
        }

        var current = ResolveCurrentContext();
        var currentLabel = allIndexesSelected
            ? "All indexes"
            : current != null ? DistrictLabel(current.WorldId, current.TerritoryTypeId) : "Select district...";

        ImGui.SetNextItemWidth(dropdownWidth);
        using var style = Styles.GoldCombo();
        if (ImGui.BeginCombo("##wardinfodistrict", currentLabel))
        {
            if (ImGui.Selectable("All indexes##wardinfoallindexes", allIndexesSelected))
                allIndexesSelected = true;

            ImGui.Separator();

            foreach (var d in districts)
            {
                var isSelected = !allIndexesSelected && current != null && current.WorldId == d.WorldId && current.TerritoryTypeId == d.TerritoryTypeId;
                if (ImGui.Selectable(DistrictLabel(d.WorldId, d.TerritoryTypeId, withCount: true), isSelected))
                {
                    selectedDistrict = d;
                    allIndexesSelected = false;
                }
            }
            ImGui.EndCombo();
        }
    }

    private string DistrictName(short territoryTypeId) => HousingDistricts.FromTerritoryId((ushort)territoryTypeId) ?? $"Territory {territoryTypeId}";

    private string WorldName(short worldId) =>
        dataManager.GetExcelSheet<Lumina.Excel.Sheets.World>().GetRowOrDefault((uint)worldId)?.Name.ToString() ?? "?";

    private string DistrictLabel(short worldId, short territoryTypeId, bool withCount = false)
    {
        var label = $"{DistrictName(territoryTypeId)} ({WorldName(worldId)})";
        if (!withCount) return label;

        var count = handler.CapturedWardCount(worldId, territoryTypeId);
        return count > 0 ? $"{label} - {count} captured" : label;
    }

    // Regex toggle glued to the left of the search box, matching NearbyWindow's search row
    private void DrawSearchRow()
    {
        search.Draw("Search owner/FC, ward 5, plot 12, large...");
        if (searchTermsVersion == search.Version) return;
        searchTermsVersion = search.Version;
        searchTerms        = ParseSearchTerms(search.Text);
    }

    // Plain text: the owner name contains all of it, or every term fits the plot. Regex: tried on the owner,
    // then on "Ward 5 Plot 12 Large".
    private bool MatchesSearch(PlotRow r)
    {
        if (search.IsEmpty) return true;
        if (search.UseRegex)
            return search.Matches(r.Entry.EstateOwnerName) ||
                   search.Matches($"Ward {r.WardNumber + 1} Plot {r.PlotIndex + 1} {SizeName(r.Size)}");

        // A lone letter can only usefully mean a size; nearly every owner name contains it
        if (search.Text.Trim().Length > 1 && search.Matches(r.Entry.EstateOwnerName)) return true;
        return searchTerms.Count > 0 && searchTerms.TrueForAll(term => term(r));
    }

    // Numbers match exactly, so "ward 1" doesn't also list ward 10; a bare number is either a ward or a plot
    private static List<Func<PlotRow, bool>> ParseSearchTerms(string text)
    {
        var terms = new List<Func<PlotRow, bool>>();
        foreach (Match match in SearchTermPattern.Matches(text))
        {
            if (match.Groups["number"].Success)
            {
                var wanted = int.Parse(match.Groups["number"].ValueSpan);
                if (match.Groups["kind"].Value[0] is 'w' or 'W') terms.Add(r => r.WardNumber + 1 == wanted);
                else terms.Add(r => r.PlotIndex + 1 == wanted);
                continue;
            }

            var word = match.Groups["word"].Value;
            if (int.TryParse(word, out var number))
                terms.Add(r => r.WardNumber + 1 == number || r.PlotIndex + 1 == number);
            else if (ParseSize(word) is { } size)
                terms.Add(r => r.Size == size);
            else
                terms.Add(r => r.Entry.EstateOwnerName.Contains(word, StringComparison.OrdinalIgnoreCase));
        }
        return terms;
    }

    private static byte? ParseSize(string word) => word.ToLowerInvariant() switch
    {
        "s" or "small"  => 0,
        "m" or "medium" => 1,
        "l" or "large"  => 2,
        _               => null,
    };

    private void DrawToolbar()
    {
        DrawHideOwnedButton();
        ImGui.SameLine();
        DrawTenantFilterDropdown();
        ImGui.SameLine();
        DrawPlotSubsetDropdown();
        ImGui.SameLine();
        DrawSizeFilterDropdown();
    }

    private void DrawHideOwnedButton()
    {
        // Gold while it's hiding something
        using (hideOwned ? Styles.GoldButton() : Styles.GreyButton())
        {
            if (ImGui.Button("Hide owned##wardinfohideowned"))
                hideOwned = !hideOwned;
        }
    }

    // Tenant is per-ward, so this effectively filters wards. Multi-select: each checkbox is independent.
    private void DrawTenantFilterDropdown()
    {
        var preview = (showUnrestricted, showFcOnly, showPrivateOnly) switch
        {
            (true,  true,  true)  => "Any tenant",
            (false, false, false) => "No tenants",
            _ => string.Join("+", new[] { (showUnrestricted, "Any"), (showFcOnly, "FC"), (showPrivateOnly, "Private") }
                .Where(t => t.Item1).Select(t => t.Item2)),
        };

        ImGui.SetNextItemWidth(100);
        using var style = Styles.GoldCombo();
        if (ImGui.BeginCombo("##wardinfotenantfilter", preview))
        {
            using var boxes = Styles.GoldCheckbox();
            ImGui.Checkbox("Unrestricted##wardinfotenantunrestricted", ref showUnrestricted);
            ImGui.Checkbox("FC##wardinfotenantfc",                     ref showFcOnly);
            ImGui.Checkbox("Private##wardinfotenantprivate",           ref showPrivateOnly);
            ImGui.EndCombo();
        }
    }

    // Plots 1-30 are the main area, 31-60 the subdivision. Every plot is one or the other, so no fail-open case.
    private void DrawPlotSubsetDropdown()
    {
        var preview = (showMainPlots, showSubdivisionPlots) switch
        {
            (true,  true)  => "All plots",
            (false, false) => "No plots",
            (true,  false) => "Main",
            (false, true)  => "Subdivision",
        };

        ImGui.SetNextItemWidth(100);
        using var style = Styles.GoldCombo();
        if (ImGui.BeginCombo("##wardinfoplotsubset", preview))
        {
            using var boxes = Styles.GoldCheckbox();
            ImGui.Checkbox("Main##wardinfoplotmain",               ref showMainPlots);
            ImGui.Checkbox("Subdivision##wardinfoplotsubdivision", ref showSubdivisionPlots);
            ImGui.EndCombo();
        }
    }

    // Checkboxes keep the popup open across clicks, unlike Selectable.
    private void DrawSizeFilterDropdown()
    {
        var preview = (showSmall, showMedium, showLarge) switch
        {
            (true,  true,  true)  => "All sizes",
            (false, false, false) => "No sizes",
            _ => string.Join("+", new[] { (showSmall, "S"), (showMedium, "M"), (showLarge, "L") }
                .Where(t => t.Item1).Select(t => t.Item2)),
        };

        ImGui.SetNextItemWidth(90);
        using var style = Styles.GoldCombo();
        if (ImGui.BeginCombo("##wardinfosizefilter", preview))
        {
            using var boxes = Styles.GoldCheckbox();
            ImGui.Checkbox("Small##wardinfosizesmall",   ref showSmall);
            ImGui.Checkbox("Medium##wardinfosizemedium", ref showMedium);
            ImGui.Checkbox("Large##wardinfosizelarge",   ref showLarge);
            ImGui.EndCombo();
        }
    }

    // "Find apartment" and Sweep share the right edge of the docked header as one group.
    private void DrawDockedButtonsRightAligned()
    {
        const string apartmentLabel = "Find apartment##wardinfoapartment";
        var sweepLabel = handler.IsSweeping
            ? $"Cancel ({handler.SweptCount}/{handler.SweepTotal})##wardinfosweep"
            : "Sweep this ward list##wardinfosweep";

        var style = ImGui.GetStyle();
        var width = ButtonWidth(apartmentLabel) + style.ItemSpacing.X + ButtonWidth(sweepLabel);
        var avail = ImGui.GetContentRegionAvail().X;
        if (avail > width)
            ImGui.SetCursorPosX(ImGui.GetCursorPosX() + avail - width);

        DrawFindApartmentButton(apartmentLabel);
        ImGui.SameLine();
        DrawSweepButton(sweepLabel);
    }

    private static float ButtonWidth(string label) =>
        ImGui.CalcTextSize(label.Split('#')[0]).X + ImGui.GetStyle().FramePadding.X * 2;

    // Docked only, so it always targets the district the native menu shows. Progress shows in ApartmentSweepWindow.
    private void DrawFindApartmentButton(string label)
    {
        var current = handler.LastLandIdent;
        var lifestream = apartmentSweep.IsLifestreamAvailable;

        ImGui.BeginDisabled(handler.IsSweeping || !apartmentSweep.CanStart(current));
        if (ImGui.Button(label) && current != null)
            apartmentSweep.Start(current);
        ImGui.EndDisabled();
        if (ImGui.IsItemHovered(ImGuiHoveredFlags.AllowWhenDisabled))
            Ui.Tooltip(lifestream
                ? "Visits every apartment building in this district (ward 1-30, main and subdivision)\nand stops at the first one with a vacant room. Uses Lifestream for travel."
                : "Requires Lifestream to be installed and loaded.");
    }

    private void DrawSweepButton(string label)
    {
        if (handler.IsSweeping)
        {
            if (ImGui.Button(label))
                handler.CancelSweep();
            return;
        }

        ImGui.BeginDisabled(!handler.CanSweep || apartmentSweep.IsRunning);
        if (ImGui.Button(label))
            handler.StartSweep();
        ImGui.EndDisabled();
        if (ImGui.IsItemHovered())
            Ui.Tooltip("Clicks through the wards currently shown in the open menu to fill in the table faster.\nOnly runs while you keep the menu open.");
    }

    // Standalone counterpart to Sweep: sweeps every district on this world in turn. Cancel stops it at any point.
    private string AutoSweepButtonLabel() => handler.IsAutoSweeping
        ? $"Cancel ({handler.AutoSweepCurrentDistrict}: {handler.SweptCount}/{handler.SweepTotal})##wardinfoautosweep"
        : "Sweep all districts##wardinfoautosweep";

    // Label comes from Draw(), which also needs it to size the district dropdown.
    private void DrawAutoSweepAllButtonRightAligned(string label)
    {
        var width = ImGui.CalcTextSize(label.Split('#')[0]).X + ImGui.GetStyle().FramePadding.X * 2;
        var avail = ImGui.GetContentRegionAvail().X;
        if (avail > width)
            ImGui.SetCursorPosX(ImGui.GetCursorPosX() + avail - width);

        if (handler.IsAutoSweeping)
        {
            if (ImGui.Button(label))
                handler.CancelAutoSweepAll();
            return;
        }

        ImGui.BeginDisabled(!handler.CanAutoSweepAll || apartmentSweep.IsRunning);
        if (ImGui.Button(label))
            handler.StartAutoSweepAll();
        ImGui.EndDisabled();
        if (!handler.HasAutoSweepDistricts)
        {
            if (ImGui.IsItemHovered(ImGuiHoveredFlags.AllowWhenDisabled))
                Ui.Tooltip("Pick the districts to check under Settings > Housing first.");
        }
        else if (ImGui.IsItemHovered())
            Ui.Tooltip("Teleports to each housing district's gateway aetheryte, opens its ward menu, and sweeps it - repeating until every district is done.\nRuns unattended once started; press Cancel to stop early.");
    }

    // Invisible Selectable spanning every column for full-row hover, like NearbyWindow. Tooltip shows the address.
    // Click hands the address to Lifestream /li, which handles the travel; an open ward menu is closed first.
    private void DrawWardCell(PlotRow r)
    {
        var world    = WorldName(r.WorldId);
        var district = DistrictName(r.TerritoryTypeId);
        var isLastClicked = lastClickedPlot == (r.WorldId, r.TerritoryTypeId, r.WardNumber, r.PlotIndex);

        bool clicked;
        using (ImRaii.PushColor(ImGuiCol.Header,        isLastClicked ? Theme.ColGoldMid : Vector4.Zero).Push(ImGuiCol.HeaderHovered, Theme.ColGoldSub).Push(ImGuiCol.HeaderActive,  Theme.ColGoldMid))
        {
            clicked = ImGui.Selectable(
                $"{r.WardNumber + 1}##row{r.WorldId}_{r.TerritoryTypeId}_{r.WardNumber}_{r.PlotIndex}",
                isLastClicked, ImGuiSelectableFlags.SpanAllColumns);
        }

        if (ImGui.IsItemHovered())
            Ui.Tooltip($"{world}, {district}, Ward {r.WardNumber + 1} ({TenantTag(r.Tenant)}), Plot {r.PlotIndex + 1}");

        if (clicked)
        {
            lastClickedPlot = (r.WorldId, r.TerritoryTypeId, r.WardNumber, r.PlotIndex);
            var address = $"{world}, {district}, ward {r.WardNumber + 1}, plot {r.PlotIndex + 1}";
            var placard = config.WardInfoOpenPlacard && !r.Entry.IsOwned ? address : null;
            handler.RunOnceMenusClosed(() =>
            {
                teleport(address);
                openPlacard(placard);
            });
        }
    }

    // Mirrors the native Owner/Price column: green if visitors allowed, red if not. Unowned plots tag the allowed tenant type.
    private static void DrawOwner(PlotRow r)
    {
        string label;
        Vector4 color;
        if (!r.Entry.IsOwned)
        {
            label = $"{FormatPrice(r.Entry.HousePrice)} ({TenantTag(r.Tenant)})";
            color = Theme.ColWhite;
        }
        else
        {
            var isFc = (r.Entry.InfoFlags & HousingFlags.OwnedByFC) != 0;
            label = isFc ? $"«{r.Entry.EstateOwnerName}»" : r.Entry.EstateOwnerName;
            var open = (r.Entry.InfoFlags & HousingFlags.VisitorsAllowed) != 0;
            color = open ? Theme.ColGreen : Theme.ColRed;
        }

        Ui.ColoredText(color, label);
    }

    private static string TenantTag(TenantType tenant) => tenant switch
    {
        TenantType.FreeCompany => "FC",
        TenantType.Personal    => "Private",
        _                      => "FC+Private",
    };

    // "17.000m" reads as more precise than the game ever actually shows; trim to "17m", "3.562m", etc.
    private static string FormatPrice(uint price) =>
        $"{(price / 1000000f).ToString("0.###", System.Globalization.CultureInfo.InvariantCulture)}m";

    private static string OwnerSortKey(HouseInfoEntry entry) => entry.IsOwned
        ? entry.EstateOwnerName
        : $"{entry.HousePrice:D10}"; // zero-padded so price sorts numerically as text

    private static string SizeLabel(byte? size) => size switch
    {
        0 => "S",
        1 => "M",
        2 => "L",
        _ => "?",
    };

    private static string SizeName(byte? size) => size switch
    {
        0 => "Small",
        1 => "Medium",
        2 => "Large",
        _ => "",
    };

    private unsafe AtkUnitBase* GetAddon()
    {
        return Addons.GetVisibleAddon(AddonNames.HousingSelectBlock);
    }
}
