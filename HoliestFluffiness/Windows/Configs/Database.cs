using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Numerics;
using System.Text;
using Dalamud.Bindings.ImGui;
using Dalamud.Interface;
using Dalamud.Interface.Utility.Raii;
using HoliestFluffiness.Handlers;

namespace HoliestFluffiness.Windows;

public partial class ConfigWindow
{
    private readonly CharacterUpdateHandler characterUpdate;

    private static string FormatStatNum(long n, bool shorten) => TextFormat.Number(n, shorten);

    private static string CsvEscape(string? s)
    {
        if (string.IsNullOrEmpty(s)) return "";
        return s.Contains(',') || s.Contains('"') || s.Contains('\n') || s.Contains('\r')
            ? $"\"{s.Replace("\"", "\"\"")}\""
            : s;
    }

    private void DrawDatabaseSection()
    {
        BeginSection("Database", "Tracks info for your own characters only, across every world and data center you play on. " +
            "Everything is stored in a local SQLite database on your machine, nothing is ever sent anywhere.",
            afterTitle: configuration.CharactersDbEnabled ? DrawTitleExportButton : null);

        // The updater takes over the whole page while it runs, same as Bids
        if (DrawBulkRun(characterUpdate))
        {
            EndSection();
            return;
        }

        if (configuration.CharactersDbEnabled && csvExportMessage != null)
        {
            SectionRow();
            Ui.DimmedText(csvExportMessage);
        }

        if (BeginFeature("Character database##dbenabled", configuration.CharactersDbEnabled, v => configuration.CharactersDbEnabled = v,
                "Keeps gil, houses, items and more for each of your characters. This also enables the /hw command"))
        {
            ImGui.BeginDisabled(!configuration.CharactersDbEnabled);
            ConfigCheckbox(
                "Shorten numbers##dbshortennumbers",
                configuration.CharactersDbShortenNumbers,
                v => configuration.CharactersDbShortenNumbers = v,
                "Displays large numbers as 100K, 1.2M, 3.4B, etc. instead of the full value");

            ConfigCheckbox(
                "Enable FC points tracking##fcpointstracking",
                configuration.FcPointsTrackingEnabled,
                v => configuration.FcPointsTrackingEnabled = v,
                "Unlike gil/MGP, FC points can only be read by opening the FC window. With this on, " +
                "the plugin briefly opens it once per login (if you're in an FC) and closes it again to " +
                "grab the value.");

            ImGui.EndDisabled();
            EndFeature();
        }

        if (configuration.CharactersDbEnabled)
        {
            Feature("Copy character folder##chrfoldercopy", configuration.CharacterFolderCopyEnabled,
                v => configuration.CharacterFolderCopyEnabled = v,
                "Adds an Import section to /hchr that copies keybinds, HUD layout, hotbars and other settings " +
                "from the character you are on into another one. Their old files are backed up first.");

            DrawUpdater();
            DrawDatabaseStats();
        }

        EndSection(10);
    }

    private void DrawDatabaseStats()
    {
        if (!FeatureRow("dbstats", "Did you know?", "Fun numbers about all your characters put together.",
                false, null, null, true, true)) return;

        var stats         = characterDb.GetStats();
        var count         = stats.Count;
        var totalGil      = stats.TotalGil;
        var totalMgp      = stats.TotalMgp;
        var withFc        = stats.WithFc;
        var uniqueFc      = stats.UniqueFc;
        var uniqueFcHouse = stats.UniqueFcHouse;
        var withHouse     = stats.WithPrivateHouse;
        var loneWolves    = count - withFc;
        var withStory     = stats.WithSearchInfo;
        var richest       = stats.Richest;
        var avgGil        = stats.AverageGil;
        var totalCeruleum = stats.InventoryTotals.GetValueOrDefault(10155u);
        var totalMagitek  = stats.InventoryTotals.GetValueOrDefault(10373u);
        var totalFcPoints = stats.TotalFcPoints;

        var shorten  = configuration.CharactersDbShortenNumbers;
        var statNums = new[]
        {
            FormatStatNum(count, shorten), FormatStatNum(withFc, shorten), FormatStatNum(loneWolves, shorten),
            FormatStatNum(uniqueFcHouse, shorten), FormatStatNum(withHouse, shorten), FormatStatNum(withStory, shorten),
            FormatStatNum(totalGil, shorten), FormatStatNum(avgGil, shorten),
        };
        var statLabels = new[]
        {
            $"character{(count == 1 ? "" : "s")} are indexed",
            $"are in a free company ({uniqueFc:N0} being unique)",
            $"lone {(loneWolves == 1 ? "wolf roams" : "wolves roam")} without a free company",
            $"free {(uniqueFcHouse == 1 ? "company has" : "companies have")} a house",
            $"character{(withHouse == 1 ? "" : "s")} have a private house",
            $"character{(withStory == 1 ? "" : "s")} have written their search comment",
            "gil is spread across all your characters",
            "is the average gil per character",
        };

        var numColW = statNums.Max(n => ImGui.CalcTextSize(n).X) + 4f;
        using (ImRaii.PushColor(ImGuiCol.Text, Theme.ColWhiteDim))
        {
            SectionRow();
            if (ImGui.BeginTable("##dbstats", 2, ImGuiTableFlags.None, new Vector2(featureRight - ImGui.GetCursorScreenPos().X, 0)))
            {
                ImGui.TableSetupColumn("##n", ImGuiTableColumnFlags.WidthFixed, numColW);
                ImGui.TableSetupColumn("##l", ImGuiTableColumnFlags.WidthStretch);

                for (var i = 0; i < statNums.Length; i++)
                {
                    ImGui.TableNextRow();
                    ImGui.TableSetColumnIndex(0);
                    ImGui.SetCursorPosX(ImGui.GetCursorPosX() + numColW - ImGui.CalcTextSize(statNums[i]).X);
                    Ui.GoldText(statNums[i]);
                    ImGui.TableSetColumnIndex(1);
                    ImGui.TextUnformatted(statLabels[i]);
                }

                if (richest != null)
                {
                    var richestNum = FormatStatNum(richest.Gil, shorten);
                    ImGui.TableNextRow();
                    ImGui.TableSetColumnIndex(0);
                    ImGui.SetCursorPosX(ImGui.GetCursorPosX() + numColW - ImGui.CalcTextSize(richestNum).X);
                    Ui.GoldText(richestNum);
                    ImGui.TableSetColumnIndex(1);
                    ImGui.TextUnformatted($"is the highest gil amount, owned by {richest.Name} @ {richest.World}");
                }

                foreach (var (num, label) in new[]
                {
                    (FormatStatNum(totalMgp, shorten), "MGP across all your characters"),
                    (FormatStatNum(totalFcPoints, shorten), "FC points earned across your unique free companies"),
                    (FormatStatNum(totalCeruleum, shorten), "Ceruleum Tanks across all your characters"),
                    (FormatStatNum(totalMagitek, shorten), "Magitek Repair Materials across all your characters"),
                })
                {
                    ImGui.TableNextRow();
                    ImGui.TableSetColumnIndex(0);
                    ImGui.SetCursorPosX(ImGui.GetCursorPosX() + numColW - ImGui.CalcTextSize(num).X);
                    Ui.GoldText(num);
                    ImGui.TableSetColumnIndex(1);
                    ImGui.TextUnformatted(label);
                }

                ImGui.EndTable();
            }
        }
        EndFeature();
    }

    // Beside the big section title, nudged down so it sits on the title's middle
    private void DrawTitleExportButton()
    {
        var titleH = ImGui.GetItemRectSize().Y;
        ImGui.SetCursorPosY(ImGui.GetCursorPosY() + Math.Max(0, (titleH - ImGui.GetFrameHeight()) / 2));
        using (ButtonStyle())
        {
            DrawExportButton();
        }
    }

    private void DrawExportButton()
    {
        if (Widgets.Button(FontAwesomeIcon.FileExport, "Export CSV##dbexport"))
        {
            var tracked = LoginInfoHandler.TrackedItems.ToList();
            var sb = new StringBuilder();
            sb.AppendLine(string.Join(",", new[] { "Key", "Name", "World", "DataCenter", "Slot", "FreeCompany", "FcLeader", "SearchInfo",
                "PrivateHouse", "FcHouse", "Gil", "Mgp", "FcPoints" }
                .Concat(tracked.Select(t => CsvEscape(t.Value)))
                .Append("LastSeen")));
            foreach (var r in characterDb.GetAll().OrderBy(r => r.World).ThenBy(r => r.SlotSortKey))
            {
                var items = r.ParseInventory();
                sb.AppendLine(string.Join(",", new[]
                    {
                        CsvEscape(r.Key), CsvEscape(r.Name), CsvEscape(r.World), CsvEscape(r.DataCenter),
                        r.Slot > 0 ? r.Slot.ToString() : "", CsvEscape(r.FreeCompany),
                        string.IsNullOrEmpty(r.FreeCompany) ? "" : r.FcLeader ? "true" : "false",
                        CsvEscape(r.SearchInfo), CsvEscape(r.PrivateHouse), CsvEscape(r.FcHouse),
                        r.Gil < 0 ? "" : r.Gil.ToString(),
                        r.Mgp < 0 ? "" : r.Mgp.ToString(),
                        r.FcPoints < 0 ? "" : r.FcPoints.ToString(),
                    }
                    .Concat(tracked.Select(t => items.TryGetValue(t.Key, out var qty) ? qty.ToString() : ""))
                    .Append(r.LastSeen.ToLocalTime().ToString("yyyy-MM-ddTHH:mm:sszzz"))));
            }
            var csv = sb.ToString();
            fileDialogManager.SaveFileDialog("Export characters", "CSV{.csv}", "characters_export.csv", ".csv",
                // BOM so Excel reads names with accents as UTF-8 instead of the system codepage
                (ok, path) => { if (ok) { File.WriteAllText(path, csv, new UTF8Encoding(true)); csvExportMessage = $"Saved: {path}"; } },
                pluginInterface.ConfigDirectory.FullName);
        }
    }

    private static List<CharacterRecord> OrderForBulkUpdate(IEnumerable<CharacterRecord> chars) =>
        chars.OrderBy(r => r.World).ThenBy(r => r.SlotSortKey).ToList();

    // Stale: last seen over N days ago, or never logged into (Gil never read). Rebuilt only when the table,
    // the day setting, or someone's cutoff changes, not filtered and sorted every frame.
    private IReadOnlyList<CharacterRecord>? staleSource;
    private int                             staleDays = -1;
    private long                            staleBuiltMs;
    private List<CharacterRecord>           staleCache = [];

    private List<CharacterRecord> StaleForBulkUpdate(IReadOnlyList<CharacterRecord> all, int days)
    {
        var now = Environment.TickCount64;
        if (ReferenceEquals(all, staleSource) && days == staleDays && now - staleBuiltMs < 30_000) return staleCache;
        var cutoff   = DateTime.UtcNow.AddDays(-days);
        staleCache   = OrderForBulkUpdate(all.Where(r => IsStale(r, cutoff)));
        staleSource  = all;
        staleDays    = days;
        staleBuiltMs = now;
        return staleCache;
    }

    private static bool IsStale(CharacterRecord r, DateTime cutoffUtc) => r.Gil < 0 || r.LastSeen < cutoffUtc;

    private void DrawUpdater()
    {
        var all   = characterDb.GetAllCached();
        var days  = configuration.CharactersDbStaleDays;
        var stale = StaleForBulkUpdate(all, days);

        // No switch and nothing to count as on, so the row says how many are stale instead
        if (!FeatureRow("dbupdater", "Update stale characters",
                "Logs into the characters you haven't played in a while, one by one, to refresh their info. " +
                "Ones only seen on the character select screen count as stale too.",
                false, null, $"{stale.Count} of {all.Count} stale", true, true)) return;

        ConfigInputInt("Days until a character is stale##dbstaledays", days, 0, 3650,
            v => configuration.CharactersDbStaleDays = v, width: 90,
            desc: "Only characters last seen longer ago than this get logged in");

        ImGui.Dummy(new Vector2(0, 2));
        SectionRow();
        var busy = BulkRunBusyReason();
        using (Styles.PrimaryButton())
        using (ImRaii.Disabled(stale.Count == 0 || busy != null))
        {
            if (Widgets.Button(FontAwesomeIcon.SyncAlt, stale.Count == 0 ? "Nothing is stale##dbupdatestale" : $"Update {stale.Count} stale##dbupdatestale"))
                characterUpdate.Start(stale);
        }
        if (busy != null && ImGui.IsItemHovered(ImGuiHoveredFlags.AllowWhenDisabled)) Ui.Tooltip(busy);
        ImGui.SameLine();
        using (Styles.GreyButton())
        using (ImRaii.Disabled(all.Count == 0 || busy != null))
        {
            if (Widgets.Button(FontAwesomeIcon.Users, $"Update all {all.Count}##dbupdateall"))
                characterUpdate.Start(OrderForBulkUpdate(all));
        }
        if (busy != null && ImGui.IsItemHovered(ImGuiHoveredFlags.AllowWhenDisabled)) Ui.Tooltip(busy);
        EndFeature();
    }
}
