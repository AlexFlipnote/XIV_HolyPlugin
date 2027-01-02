using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using Dalamud.Bindings.ImGui;
using Dalamud.Interface.Utility.Raii;
using Dalamud.Interface.Utility;
using HoliestFluffiness.Handlers;

namespace HoliestFluffiness.Windows;

public sealed partial class ProcessMonitorWindow
{
    // ---------------------------------------------------------------- sources

    private const int SCName = 0, SCAuthor = 1, SCVersion = 2, SCStatus = 3, SCRepo = 4;

    // Installed plugins grouped by source (official, third-party, dev). Multi-repo installs list the loaded copy
    // and put every copy under Duplicates. Unused custom repos go last as clean-up candidates.
    private void DrawSources()
    {
        handler.RefreshSources();
        var all = handler.Sources;
        if (all.Count == 0) { Ui.DimmedText("Reading installed plugins..."); return; }

        Widgets.SearchField("##hdbgSrcSearch", "Search name, author or repo", ref sourceSearch, 240 * ImGuiHelpers.GlobalScale, 100);

        // One entry per InternalName in the main sections, preferring the loaded copy
        var groups     = all.GroupBy(s => s.InternalName).ToList();
        var primary    = groups.Select(g => g.FirstOrDefault(s => s.IsLoaded) ?? g.First()).ToList();
        var duplicates = groups.Where(g => g.Count() > 1).SelectMany(g => g).ToList();

        var official   = primary.Where(s => !s.IsDev && !s.IsThirdParty).ToList();
        var thirdParty = primary.Where(s => !s.IsDev && s.IsThirdParty).ToList();
        var dev        = primary.Where(s => s.IsDev).ToList();

        // Repos in Dalamud's list that no installed copy (loaded or not) was installed from
        var usedUrls = new HashSet<string>(all.Where(s => s.IsThirdParty).Select(s => NormUrl(s.Url)));
        var unused   = handler.Repos?.Where(r => !usedUrls.Contains(NormUrl(r.Url))).ToList();

        repoListings.Clear();
        officialListing = null;
        if (handler.Listings is { } lists)
            foreach (var l in lists)
            {
                if (!l.IsThirdParty) officialListing ??= l;
                else repoListings.TryAdd(NormUrl(l.Url), l);
            }
        installedNames.Clear();
        foreach (var s in all) installedNames.Add(s.InternalName);

        repoPos.Clear();
        if (handler.Repos is { } repoList)
            for (var i = 0; i < repoList.Count; i++)
                repoPos.TryAdd(NormUrl(repoList[i].Url), i + 1);

        var loaded = primary.Count(s => s.IsLoaded);
        ImGui.SameLine();
        Ui.DimmedText($"{primary.Count} installed, {loaded} enabled, {thirdParty.Count} third-party");

        if (!ImGui.BeginChild("##hdbgSrcScroll", Vector2.Zero)) { ImGui.EndChild(); return; }

        using (ImRaii.PushColor(ImGuiCol.Header,        Styles.Themed(Theme.ColPrimary, ImGuiCol.Header)).Push(ImGuiCol.HeaderHovered, Styles.Themed(Theme.ColGoldSub, ImGuiCol.HeaderHovered)).Push(ImGuiCol.HeaderActive,  Styles.Themed(Theme.ColGoldMid, ImGuiCol.HeaderActive)))
        {

            var open = config.HdebugSrcOfficialOpen;
            SourceSection("Official", official, false, ref open,
                          "Installed from Dalamud's main repo. These go through Dalamud's review.");
            if (open != config.HdebugSrcOfficialOpen) { config.HdebugSrcOfficialOpen = open; config.Save(); }

            open = config.HdebugSrcThirdPartyOpen;
            SourceSection("Third-party", thirdParty, true, ref open,
                          "Installed from custom repos added in Dalamud's settings. Not reviewed by Dalamud.");
            if (open != config.HdebugSrcThirdPartyOpen) { config.HdebugSrcThirdPartyOpen = open; config.Save(); }

            if (dev.Count > 0)
            {
                open = config.HdebugSrcDevOpen;
                SourceSection("Dev", dev, false, ref open, "Loaded from a local folder (dev plugin locations).");
                if (open != config.HdebugSrcDevOpen) { config.HdebugSrcDevOpen = open; config.Save(); }
            }

            if (duplicates.Count > 0)
            {
                open = config.HdebugSrcDuplicatesOpen;
                SourceSection("Duplicates", duplicates, true, ref open,
                              "Plugins installed from more than one source. Only one copy can be loaded; the rest just take up space.",
                              duplicates.Select(d => d.InternalName).Distinct().Count());
                if (open != config.HdebugSrcDuplicatesOpen) { config.HdebugSrcDuplicatesOpen = open; config.Save(); }
            }

            if (handler.Listings is { } listings)
            {
                open = config.HdebugSrcOverlapOpen;
                OverlapSection(listings, all, ref open);
                if (open != config.HdebugSrcOverlapOpen) { config.HdebugSrcOverlapOpen = open; config.Save(); }
            }

            if (unused is { Count: > 0 })
            {
                open = config.HdebugSrcUnusedReposOpen;
                UnusedRepoSection(unused, ref open);
                if (open != config.HdebugSrcUnusedReposOpen) { config.HdebugSrcUnusedReposOpen = open; config.Save(); }
            }
        }
        ImGui.EndChild();
    }

    // Compare repo urls loosely: case, surrounding spaces and a trailing slash do not matter
    private static string NormUrl(string url) => url.Trim().TrimEnd('/').ToLowerInvariant();

    private static ImGuiTableFlags SourceTableFlags =>
        ConfigTable.Lines | ImGuiTableFlags.PadOuterX | ImGuiTableFlags.SizingStretchProp |
        ImGuiTableFlags.Sortable | ImGuiTableFlags.Resizable;

    // A collapsible header plus its table. `open` is the remembered state going in and the new state coming out.
    private void SourceSection(string title, List<PluginSourceRow> rows, bool showRepo, ref bool open, string tip, int countOverride = -1)
    {
        var shown = rows.Where(MatchesSourceSearch).ToList();
        var count = countOverride >= 0 ? countOverride : rows.Count;

        ImGui.SetNextItemOpen(open, ImGuiCond.Always);
        open = ImGui.CollapsingHeader($"{title} ({count})##src{title}");
        Ui.TooltipOnHover(tip);
        if (!open) return;

        if (shown.Count == 0)
        {
            Ui.DimmedText(rows.Count == 0 ? "  None" : "  No matches");
            ImGui.Spacing();
            return;
        }

        if (!ImGui.BeginTable($"##srcTbl{title}", showRepo ? 5 : 4, SourceTableFlags)) return;

        // Repo gets the room; without it the name column takes the slack instead
        ImGui.TableSetupColumn("Plugin",  ImGuiTableColumnFlags.WidthStretch | ImGuiTableColumnFlags.DefaultSort, showRepo ? 1.3f : 2.4f);
        ImGui.TableSetupColumn("Author",  ImGuiTableColumnFlags.WidthStretch, 1f);
        ImGui.TableSetupColumn("Version", ImGuiTableColumnFlags.WidthStretch, 0.55f);
        ImGui.TableSetupColumn("Status",  ImGuiTableColumnFlags.WidthStretch, 0.55f);
        if (showRepo) ImGui.TableSetupColumn("Repo", ImGuiTableColumnFlags.WidthStretch, 3.2f);
        Styles.TableHeadersRow();

        var specs = ImGui.TableGetSortSpecs();
        int col = SCName; var asc = true;
        if (!specs.IsNull && specs.SpecsCount > 0)
        {
            col = specs.Specs.ColumnIndex;
            asc = specs.Specs.SortDirection == ImGuiSortDirection.Ascending;
        }
        shown.Sort((a, b) =>
        {
            var c = col switch
            {
                SCAuthor  => string.Compare(a.Author, b.Author, StringComparison.OrdinalIgnoreCase),
                SCVersion => string.Compare(a.Version, b.Version, StringComparison.OrdinalIgnoreCase),
                SCStatus  => b.IsLoaded.CompareTo(a.IsLoaded),
                SCRepo    => CompareRepo(a.IsThirdParty ? a.Url : null, b.IsThirdParty ? b.Url : null),
                _         => string.Compare(a.Name, b.Name, StringComparison.OrdinalIgnoreCase),
            };
            if (!asc) c = -c;
            // Secondary: enabled before disabled, then A-Z
            if (c == 0) c = b.IsLoaded.CompareTo(a.IsLoaded);
            if (c == 0) c = string.Compare(a.Name, b.Name, StringComparison.OrdinalIgnoreCase);
            return c;
        });

        foreach (var s in shown)
        {
            ImGui.TableNextRow();
            ConfigTable.HoverRow();

            ImGui.TableSetColumnIndex(SCName);
            var nameCol = !s.IsLoaded ? Theme.ColWhiteDim : s.IsSelf ? Theme.ColGold : Theme.ColWhite;
            Ui.ColoredText(nameCol, s.Name);
            if (ImGui.IsItemHovered() && s.Name != s.InternalName) Ui.Tooltip(s.InternalName);
            SourceTags(s);

            ImGui.TableSetColumnIndex(SCAuthor);
            Ui.DimmedText(s.Author.Length > 0 ? s.Author : "-");

            ImGui.TableSetColumnIndex(SCVersion);
            Ui.DimmedText(s.Version.Length > 0 ? s.Version : "-");

            ImGui.TableSetColumnIndex(SCStatus);
            if (s.IsLoaded) ImGui.TextUnformatted("Enabled"); else Ui.DimmedText("Disabled");

            if (showRepo && ImGui.TableSetColumnIndex(SCRepo))
            {
                Ui.DimmedText(RepoText(s));
                // The column can be narrower than a long url; the tooltip has all of it plus what the repo offers
                if (ImGui.IsItemHovered() && !s.IsDev) RepoTooltip(s.IsThirdParty ? s.Url : null);
            }
        }
        ImGui.EndTable();
        ImGui.Spacing();
    }

    private readonly record struct OverlapRow(string Name, string InternalName, string Version, string Url, bool IsThirdParty,
                                              bool InstalledHere, bool LoadedHere, bool InstalledAnywhere);

    // Plugins that more than one enabled repo offers, one row per (plugin, repo). Shows which copy is
    // installed, and calls out repos whose whole catalogue is available elsewhere, since those can go.
    private void OverlapSection(List<RepoListing> listings, List<PluginSourceRow> installed, ref bool open)
    {
        // InternalName -> every enabled repo offering it (a repo listing a plugin twice counts once)
        var offers = new Dictionary<string, List<(RepoListing Repo, string Name, string Version)>>();
        foreach (var repo in listings)
        {
            if (!repo.IsEnabled) continue;
            foreach (var (iname, name, ver) in repo.Plugins)
            {
                if (!offers.TryGetValue(iname, out var list)) offers[iname] = list = [];
                if (!list.Any(o => ReferenceEquals(o.Repo, repo))) list.Add((repo, name, ver));
            }
        }

        bool FromRepo(PluginSourceRow s, RepoListing r) =>
            !s.IsDev && (r.IsThirdParty ? s.IsThirdParty && NormUrl(s.Url) == NormUrl(r.Url) : !s.IsThirdParty);

        var installedNames = new HashSet<string>(installed.Select(s => s.InternalName));
        var installedOnly  = config.HdebugSrcOverlapInstalledOnly;
        var rows = new List<OverlapRow>();
        foreach (var (iname, list) in offers)
        {
            if (list.Count < 2) continue;
            var anywhere = installedNames.Contains(iname);
            if (installedOnly && !anywhere) continue;
            foreach (var (repo, name, ver) in list)
            {
                var copy = installed.FirstOrDefault(s => s.InternalName == iname && FromRepo(s, repo));
                rows.Add(new OverlapRow(name, iname, ver, repo.Url, repo.IsThirdParty, copy != null, copy?.IsLoaded == true, anywhere));
            }
        }

        // Third-party repos where every plugin is also offered by another enabled repo
        var covered = listings.Where(r => r.IsEnabled && r.IsThirdParty && r.Plugins.Count > 0 &&
                                          r.Plugins.All(p => offers.TryGetValue(p.InternalName, out var l) && l.Count > 1))
                              .Select(r => r.Url).ToList();
        covered.Sort(CompareRepo);

        var pluginCount = rows.Select(r => r.InternalName).Distinct().Count();
        ImGui.SetNextItemOpen(open, ImGuiCond.Always);
        open = ImGui.CollapsingHeader($"Overlapping ({pluginCount})##srcOverlap");
        if (ImGui.IsItemHovered())
            Ui.Tooltip("Plugins offered by more than one of your enabled repos, from the lists Dalamud's installer already downloaded.\n" +
                             "Handy for spotting repos that only mirror what another repo has.");
        if (!open) return;

        using (Styles.GoldCheckbox())
        {
            if (ImGui.Checkbox("Installed only##srcOverlapInst", ref installedOnly))
            {
                config.HdebugSrcOverlapInstalledOnly = installedOnly;
                config.Save();
            }
        }
        Ui.TooltipOnHover("Only show overlaps for plugins you have installed.");

        if (covered.Count > 0)
        {
            Ui.GoldText($"{covered.Count} repo{(covered.Count == 1 ? "" : "s")} only offer{(covered.Count == 1 ? "s" : "")} plugins that another repo also has:");
            foreach (var url in covered)
            {
                Ui.DimmedText($"  {RepoLine(url)}");
                if (ImGui.IsItemHovered()) RepoTooltip(url);
            }
            ImGui.Spacing();
        }

        var shown = rows.Where(r => sourceSearch.Length == 0 ||
                                    r.Name.Contains(sourceSearch, StringComparison.OrdinalIgnoreCase) ||
                                    r.Url.Contains(sourceSearch, StringComparison.OrdinalIgnoreCase)).ToList();
        if (shown.Count == 0)
        {
            Ui.DimmedText(rows.Count == 0 ? "  None" : "  No matches");
            ImGui.Spacing();
            return;
        }

        if (!ImGui.BeginTable("##srcTblOverlap", 4, SourceTableFlags)) return;
        ImGui.TableSetupColumn("Plugin",    ImGuiTableColumnFlags.WidthStretch | ImGuiTableColumnFlags.DefaultSort, 1.3f);
        ImGui.TableSetupColumn("Version",   ImGuiTableColumnFlags.WidthStretch, 0.55f);
        ImGui.TableSetupColumn("Installed", ImGuiTableColumnFlags.WidthStretch, 0.6f);
        ImGui.TableSetupColumn("Repo",      ImGuiTableColumnFlags.WidthStretch, 3.2f);
        Styles.TableHeadersRow();

        var specs = ImGui.TableGetSortSpecs();
        int col = 0; var asc = true;
        if (!specs.IsNull && specs.SpecsCount > 0)
        {
            col = specs.Specs.ColumnIndex;
            asc = specs.Specs.SortDirection == ImGuiSortDirection.Ascending;
        }
        static int Rank(OverlapRow r) => r.LoadedHere ? 2 : r.InstalledHere ? 1 : 0;
        shown.Sort((a, b) =>
        {
            var c = col switch
            {
                1 => string.Compare(a.Version, b.Version, StringComparison.OrdinalIgnoreCase),
                2 => Rank(b).CompareTo(Rank(a)),
                3 => CompareRepo(a.IsThirdParty ? a.Url : null, b.IsThirdParty ? b.Url : null),
                _ => string.Compare(a.Name, b.Name, StringComparison.OrdinalIgnoreCase),
            };
            if (!asc) c = -c;
            // Copies of one plugin stay together, the one you use first
            if (c == 0) c = string.Compare(a.InternalName, b.InternalName, StringComparison.OrdinalIgnoreCase);
            if (c == 0) c = Rank(b).CompareTo(Rank(a));
            if (c == 0) c = a.IsThirdParty.CompareTo(b.IsThirdParty);
            return c;
        });

        foreach (var r in shown)
        {
            ImGui.TableNextRow();
            ConfigTable.HoverRow();
            ImGui.TableSetColumnIndex(0);
            if (r.InstalledAnywhere) ImGui.TextUnformatted(r.Name); else Ui.DimmedText(r.Name);
            if (ImGui.IsItemHovered() && r.Name != r.InternalName) Ui.Tooltip(r.InternalName);

            ImGui.TableSetColumnIndex(1);
            Ui.DimmedText(r.Version.Length > 0 ? r.Version : "-");

            ImGui.TableSetColumnIndex(2);
            if (r.LoadedHere)         ImGui.TextUnformatted("Enabled");
            else if (r.InstalledHere) Ui.DimmedText("Disabled");
            else                      Ui.DimmedText("-");

            ImGui.TableSetColumnIndex(3);
            Ui.DimmedText(r.IsThirdParty ? RepoLine(r.Url) : "official");
            if (ImGui.IsItemHovered()) RepoTooltip(r.IsThirdParty ? r.Url : null);
        }
        ImGui.EndTable();
        ImGui.Spacing();
    }

    // Repos added in Dalamud's settings that none of the installed plugins came from
    private void UnusedRepoSection(List<(string Url, bool Enabled)> repos, ref bool open)
    {
        var shown = repos.Where(r => sourceSearch.Length == 0 || r.Url.Contains(sourceSearch, StringComparison.OrdinalIgnoreCase)).ToList();

        ImGui.SetNextItemOpen(open, ImGuiCond.Always);
        open = ImGui.CollapsingHeader($"Unused third-party repos ({repos.Count})##srcUnused");
        if (ImGui.IsItemHovered())
            Ui.Tooltip("Custom repos in Dalamud's settings that none of your installed plugins came from.\n" +
                             "Safe to remove unless you plan to install something from them.");
        if (!open) return;

        if (shown.Count == 0) { Ui.DimmedText("  No matches"); ImGui.Spacing(); return; }

        if (!ImGui.BeginTable("##srcTblUnused", 2, SourceTableFlags)) return;
        ImGui.TableSetupColumn("Repo",   ImGuiTableColumnFlags.WidthStretch | ImGuiTableColumnFlags.DefaultSort, 6f);
        ImGui.TableSetupColumn("Status", ImGuiTableColumnFlags.WidthStretch, 0.55f);
        Styles.TableHeadersRow();

        var specs = ImGui.TableGetSortSpecs();
        int col = 0; var asc = true;
        if (!specs.IsNull && specs.SpecsCount > 0)
        {
            col = specs.Specs.ColumnIndex;
            asc = specs.Specs.SortDirection == ImGuiSortDirection.Ascending;
        }
        shown.Sort((a, b) =>
        {
            var c = col == 1 ? b.Enabled.CompareTo(a.Enabled) : CompareRepo(a.Url, b.Url);
            if (!asc) c = -c;
            if (c == 0) c = CompareRepo(a.Url, b.Url);
            return c;
        });

        foreach (var (url, enabled) in shown)
        {
            ImGui.TableNextRow();
            ConfigTable.HoverRow();
            ImGui.TableSetColumnIndex(0);
            Ui.DimmedText(RepoLine(url));
            if (ImGui.IsItemHovered()) RepoTooltip(url);
            ImGui.TableSetColumnIndex(1);
            if (enabled) ImGui.TextUnformatted("Enabled"); else Ui.DimmedText("Disabled");
        }
        ImGui.EndTable();
        ImGui.Spacing();
    }

    // Small status tags after the name; only the ones that apply
    private static void SourceTags(PluginSourceRow s)
    {
        void Tag(string text, bool bad, string tip)
        {
            ImGui.SameLine();
            if (bad) Ui.RedText(text); else Ui.DimmedText(text);
            Ui.TooltipOnHover(tip);
        }
        if (s.IsTesting)  Tag("[testing]",  false, "Running the testing build of this plugin.");
        if (s.IsOutdated) Tag("[outdated]", true,  "Built for an older Dalamud API; it will not load until it is updated.");
        if (s.IsOrphaned) Tag("[orphaned]", true,  "The repo this came from is no longer in your repo list, so it will not get updates.");
        if (s.IsBanned)   Tag("[removed]",  true,  "Banned or decommissioned by Dalamud.");
    }

    private bool MatchesSourceSearch(PluginSourceRow s) =>
        sourceSearch.Length == 0 ||
        s.Name.Contains(sourceSearch, StringComparison.OrdinalIgnoreCase) ||
        s.Author.Contains(sourceSearch, StringComparison.OrdinalIgnoreCase) ||
        s.Url.Contains(sourceSearch, StringComparison.OrdinalIgnoreCase);

    // Full repo url for third-party copies; the official repo and dev plugins get a plain word instead
    private string RepoText(PluginSourceRow s) =>
        s.IsDev ? "local" : !s.IsThirdParty ? "official" : s.Url.Length > 0 ? RepoLine(s.Url) : "-";

    // Position of each custom repo in Dalamud's settings list (1-based, same numbers as the settings page),
    // keyed by normalised url. Rebuilt every frame the Sources tab draws.
    private readonly Dictionary<string, int> repoPos = new();

    // Repo listings by normalised url, the official repo and installed InternalNames, for the repo tooltips.
    // Rebuilt every frame the Sources tab draws.
    private readonly Dictionary<string, RepoListing> repoListings = new();
    private RepoListing? officialListing;
    private readonly HashSet<string> installedNames = [];
    private const int RepoTooltipMax = 40;

    // Url, then a bullet list of what the repo offers: installed plugins bright, the rest dimmed.
    // `url` null means the official repo.
    private void RepoTooltip(string? url)
    {
        var listing = url == null ? officialListing : repoListings.GetValueOrDefault(NormUrl(url));

        ImGui.BeginTooltip();
        Ui.GoldText(url == null ? "Official repo" : RepoLine(url));
        if (listing == null)
        {
            Ui.DimmedText(handler.Listings == null
                ? "Repo contents are unavailable on this Dalamud version."
                : "Dalamud has not loaded this repo's plugin list (it may be disabled or failed to load).");
        }
        else if (listing.Plugins.Count == 0)
        {
            Ui.DimmedText("This repo offers no plugins.");
        }
        else
        {
            var plugins = listing.Plugins.DistinctBy(p => p.InternalName)
                                 .OrderByDescending(p => installedNames.Contains(p.InternalName))
                                 .ThenBy(p => p.Name, StringComparer.OrdinalIgnoreCase).ToList();
            var have = plugins.Count(p => installedNames.Contains(p.InternalName));
            Ui.DimmedText($"{plugins.Count} plugin{(plugins.Count == 1 ? "" : "s")}, {have} installed");
            foreach (var p in plugins.Take(RepoTooltipMax))
            {
                using (ImRaii.PushColor(ImGuiCol.Text, installedNames.Contains(p.InternalName) ? Theme.ColWhite : Theme.ColWhiteDim))
                {
                    ImGui.BulletText(p.Name);
                }
            }
            if (plugins.Count > RepoTooltipMax) Ui.DimmedText($"...and {plugins.Count - RepoTooltipMax} more");
        }
        ImGui.EndTooltip();
    }

    private int RepoPos(string? url) => url != null && repoPos.TryGetValue(NormUrl(url), out var p) ? p : int.MaxValue;

    // "#3  https://..." so the repo is easy to find in Dalamud's settings; just the url if it is not in the list
    private string RepoLine(string url) => RepoPos(url) is var p && p != int.MaxValue ? $"#{p}  {url}" : url;

    // Settings order first (official and local before any custom repo, unlisted ones last), then the url
    private int CompareRepo(string? a, string? b)
    {
        var c = (a == null ? 0 : RepoPos(a)).CompareTo(b == null ? 0 : RepoPos(b));
        return c != 0 ? c : string.Compare(a, b, StringComparison.OrdinalIgnoreCase);
    }
}
