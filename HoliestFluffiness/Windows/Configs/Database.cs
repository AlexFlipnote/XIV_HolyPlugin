using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Numerics;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using Dalamud.Bindings.ImGui;
using Dalamud.Interface.Utility.Raii;
using HoliestFluffiness.Handlers;

namespace HoliestFluffiness.Windows;

public partial class ConfigWindow
{
    private CancellationTokenSource? bulkUpdateCts;
    private int bulkUpdateProgress;
    private int bulkUpdateTotal;

    private readonly HouseReminderHandler houseReminderHandler;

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

        if (configuration.CharactersDbEnabled && csvExportMessage != null)
        {
            SectionRow();
            Ui.DimmedText(csvExportMessage);
        }

        ConfigCheckbox(
            "Enable character database##dbenabled",
            configuration.CharactersDbEnabled,
            v => configuration.CharactersDbEnabled = v,
            "This also enables the /hw and /ht commands");

        if (configuration.CharactersDbEnabled)
        {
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

            ConfigCheckbox(
                "Enable addresses##addressesenabled",
                configuration.AddressesEnabled,
                v => configuration.AddressesEnabled = v,
                "Adds an Addresses tab where you save housing plots under a name, and the /ht NAME command " +
                "to teleport to them through Lifestream.");

            ImGui.BeginDisabled(!configuration.AddressesEnabled);
            ConfigCheckbox(
                "Show quick-add in estate info##addressquickadd",
                configuration.AddressQuickAddEnabled,
                v => configuration.AddressQuickAddEnabled = v,
                "Puts an \"Add to addresses\" button above the estate placard (any plot, owned or for sale). " +
                "It opens the add window with the district, ward and plot already filled in.");
            ImGui.EndDisabled();

            ConfigCheckbox(
                "Allow copy character folder to other characters##chrfoldercopy",
                configuration.CharacterFolderCopyEnabled,
                v => configuration.CharacterFolderCopyEnabled = v,
                "Adds an Import section to /hchr that copies keybinds, HUD layout, hotbars and other settings " +
                "from the character you are on into another one. Their old files are backed up first.");

            ConfigCheckbox(
                "Enable private house reminder##housereminder",
                configuration.HouseReminderEnabled,
                v => configuration.HouseReminderEnabled = v,
                $"Warns on game start when a private house nears the {HouseReminderHandler.DemolitionDays} day " +
                "auto-demolition, with a button to go home. Also /hf house.");

            ImGui.BeginDisabled(!configuration.HouseReminderEnabled);
            ConfigInputInt("Days of warning##housereminderdays", configuration.HouseReminderDays, 1,
                HouseReminderHandler.DemolitionDays - 1, v => configuration.HouseReminderDays = v, width: 90,
                desc: "How many days before demolition a house shows up in the reminder");
            ImGui.SameLine();
            using (ButtonStyle())
            {
                if (ImGui.Button("Show reminder##housereminderopen"))
                    houseReminderHandler.Show();
            }
            ImGui.EndDisabled();

            ImGui.Dummy(new Vector2(0, 8));
            SectionRow();
            Ui.GoldText("Sounds");
            ImGui.Dummy(new Vector2(0, 2));

            ConfigCheckbox(
                "Play sound when a lottery bid is placed##lotterybidsound",
                configuration.LotteryBidSound,
                v => configuration.LotteryBidSound = v,
                "Plays a sound when the game confirms your lottery entry for a plot.");

            ImGui.BeginDisabled(!configuration.LotteryBidSound);
            ImGui.Dummy(new Vector2(0, 2));
            DrawSoundPicker(
                "lotterybid", "Lottery bid sound",
                SoundEngine.Bundled(SoundPaths.LotteryBid),
                configuration.LotteryBidSoundPath,
                configuration.LotteryBidSoundVolume,
                p => { configuration.LotteryBidSoundPath = p; configuration.Save(); },
                v => configuration.LotteryBidSoundVolume = v);
            ImGui.EndDisabled();

            ImGui.Dummy(new Vector2(0, 10));
            ConfigCheckbox(
                "Play sound when Collect results finds a won lottery##lotterywinsound",
                configuration.LotteryWinSound,
                v => configuration.LotteryWinSound = v,
                "Plays a sound when the Collect results button in Bids opens a placard you won. " +
                "The taskbar flashes either way.");

            ImGui.BeginDisabled(!configuration.LotteryWinSound);
            ImGui.Dummy(new Vector2(0, 2));
            DrawSoundPicker(
                "lotterywin", "Lottery win sound",
                SoundEngine.Bundled(SoundPaths.LotteryWon),
                configuration.LotteryWinSoundPath,
                configuration.LotteryWinSoundVolume,
                p => { configuration.LotteryWinSoundPath = p; configuration.Save(); },
                v => configuration.LotteryWinSoundVolume = v);
            ImGui.EndDisabled();

            DrawUpdater();

            ImGui.Dummy(new Vector2(0, 8));
            ImGui.SetCursorPosX(ImGui.GetCursorPosX() + 8f);
            Ui.GoldText("Did you know?");
            ImGui.Dummy(new Vector2(0, 2));
            SectionRow();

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
                if (ImGui.BeginTable("##dbstats", 2))
                {
                    ImGui.TableSetupColumn("##n", ImGuiTableColumnFlags.WidthFixed, numColW);
                    ImGui.TableSetupColumn("##l", ImGuiTableColumnFlags.WidthStretch);

                    for (var i = 0; i < statNums.Length; i++)
                    {
                        ImGui.TableNextRow();
                        ImGui.TableSetColumnIndex(0);
                        ImGui.SetCursorPosX(ImGui.GetCursorPosX() + numColW - ImGui.CalcTextSize(statNums[i]).X);
                        ImGui.TextUnformatted(statNums[i]);
                        ImGui.TableSetColumnIndex(1);
                        ImGui.TextUnformatted(statLabels[i]);
                    }

                    if (richest != null)
                    {
                        var richestNum = FormatStatNum(richest.Gil, shorten);
                        ImGui.TableNextRow();
                        ImGui.TableSetColumnIndex(0);
                        ImGui.SetCursorPosX(ImGui.GetCursorPosX() + numColW - ImGui.CalcTextSize(richestNum).X);
                        ImGui.TextUnformatted(richestNum);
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
                        ImGui.TextUnformatted(num);
                        ImGui.TableSetColumnIndex(1);
                        ImGui.TextUnformatted(label);
                    }

                    ImGui.EndTable();
                }
            }
        }

        EndSection(10);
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
        if (ImGui.Button("Export CSV##dbexport"))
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
        ImGui.Dummy(new Vector2(0, 8));
        SectionRow();
        Ui.GoldText("Updater");
        SectionRow();
        Ui.DimmedTextWrapped("Logs into your characters one by one to refresh their info. " +
            "Stale only picks characters not seen within the set amount of days, plus any that were " +
            "only spotted on the character select screen and never logged into.");
        ImGui.Dummy(new Vector2(0, 2));

        if (bulkUpdateTotal > 0)
        {
            SectionRow();
            Ui.DimmedText($"Processing {bulkUpdateProgress}/{bulkUpdateTotal}...");
            ImGui.SameLine();
            using (ButtonStyle())
            {
                if (ImGui.Button("Cancel##bulkupdate")) bulkUpdateCts?.Cancel();
            }
            return;
        }

        var all     = characterDb.GetAllCached();
        var days    = configuration.CharactersDbStaleDays;
        var stale   = StaleForBulkUpdate(all, days);
        var skipped = all.Count - stale.Count;
        var dayWord = days == 1 ? "day" : "days";

        ConfigInputInt("Days##dbstaledays", days, 0, 3650,
            v => configuration.CharactersDbStaleDays = v, width: 90,
            desc: "Only characters last seen longer ago than this get logged in");
        ImGui.SameLine();
        using (ButtonStyle())
        {
            ImGui.BeginDisabled(stale.Count == 0);
            if (ImGui.Button($"Update stale characters ({stale.Count})##dbupdatestale"))
                StartBulkUpdate(stale);
            ImGui.EndDisabled();
            ImGui.SameLine();
            if (ImGui.Button($"Update all characters ({all.Count})##dbupdateall"))
                StartBulkUpdate(OrderForBulkUpdate(all));
        }

        ImGui.Dummy(new Vector2(0, 2));
        SectionRow();
        Ui.DimmedText(stale.Count == 0
            ? $"All {all.Count} characters were seen within the last {days} {dayWord}, nothing is stale"
            : $"{stale.Count} will be logged in, {skipped} skipped (seen within the last {days} {dayWord})");
    }

    private void StartBulkUpdate(List<CharacterRecord> chars)
    {
        if (chars.Count == 0) return;
        chars = [.. chars]; // the stale list is a shared cache; the run gets its own copy
        Async.CancelAndDispose(ref bulkUpdateCts);
        bulkUpdateCts = new CancellationTokenSource();
        _ = RunBulkUpdateAsync(chars, bulkUpdateCts.Token);
    }

    private async Task RunBulkUpdateAsync(List<CharacterRecord> chars, CancellationToken token)
    {
        bulkUpdateTotal    = chars.Count;
        bulkUpdateProgress = 0;

        try
        {
            foreach (var rec in chars)
            {
                token.ThrowIfCancellationRequested();
                bulkUpdateProgress++;

                var loginTcs    = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
                var infoTcs     = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
                var fcPointsTcs = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
                void OnLogin()         => loginTcs.TrySetResult(true);
                void OnInfoReady()     => infoTcs.TrySetResult(true);
                void OnFcPointsReady() => fcPointsTcs.TrySetResult(true);
                clientState.Login                += OnLogin;
                loginInfoHandler.OnInfoReady      += OnInfoReady;
                loginInfoHandler.OnFcPointsReady  += OnFcPointsReady;
                try
                {
                    onSwitchCharacter(rec.Name, rec.World);
                    await loginTcs.Task.WaitAsync(TimeSpan.FromSeconds(60), token);
                    await infoTcs.Task.WaitAsync(TimeSpan.FromSeconds(30), token);
                    // FC points may still be mid-refresh (forces the FC window open/closed) after
                    // OnInfoReady fires; wait for it too so we don't switch characters mid-refresh.
                    await fcPointsTcs.Task.WaitAsync(TimeSpan.FromSeconds(20), token);
                }
                catch (TimeoutException) { /* character didn't respond in time, skip */ }
                finally
                {
                    clientState.Login                -= OnLogin;
                    loginInfoHandler.OnInfoReady      -= OnInfoReady;
                    loginInfoHandler.OnFcPointsReady  -= OnFcPointsReady;
                }
            }
        }
        finally
        {
            bulkUpdateTotal    = 0;
            bulkUpdateProgress = 0;
        }
    }
}
