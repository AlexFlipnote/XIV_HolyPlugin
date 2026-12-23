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
    // ---------------------------------------------------------------- plugins

    private void DrawPlugins()
    {
        if (handler.ReflectionError != null)
        {
            Ui.RedText("Plugin stats are unavailable on this Dalamud version.");
            Ui.DimmedTextWrapped(handler.ReflectionError);
            Ui.DimmedTextWrapped("Threads and Memory still work. /xlstats has the same data in the meantime.");
            return;
        }

        ImGui.SetNextItemWidth(200 * ImGuiHelpers.GlobalScale);
        using (Styles.SearchInput())
        {
            ImGui.InputTextWithHint("##hdbgSearch", "Search", ref pluginSearch, 100);
        }
        ImGui.SameLine();
        using (Styles.GoldCheckbox())
        {
            if (ImGui.Checkbox("Hide idle", ref hideIdlePlugins)) { config.HdebugHideIdlePlugins = hideIdlePlugins; config.Save(); }
            ImGui.SameLine();
            if (ImGui.Checkbox("Hide self", ref hideSelf)) { config.HdebugHideSelf = hideSelf; config.Save(); }
        }
        if (ImGui.IsItemHovered())
            Ui.Tooltip("Hides this plugin, whose draw time includes this window itself.");
        ImGui.SameLine();
        using (Styles.GreyButton())
        {
            if (ImGui.Button("Reset peaks")) handler.ResetStats();
        }
        if (ImGui.IsItemHovered())
            Ui.Tooltip("Clears Dalamud's draw and update history, so peaks from loading screens or plugin startup drop out.");

        ImGui.SameLine();
        var frozen = frozenPlugins != null;
        using (frozen ? Styles.BlueButton() : Styles.GreyButton())
        {
            if (ImGui.Button(frozen ? "Unfreeze##hdbgFreeze" : "Freeze##hdbgFreeze"))
                frozenPlugins = frozen ? null : handler.Plugins;
        }
        if (ImGui.IsItemHovered())
            Ui.Tooltip(frozen ? "Table is frozen. Click to resume live numbers."
                                    : "Holds the table still so the numbers stop jumping while you read them.");

        var fps     = ImGui.GetIO().Framerate;
        var frameMs = fps > 0 ? 1000.0 / fps : 0;
        var plugins = frozenPlugins ?? handler.Plugins;

        pluginBuf.Clear();
        foreach (var p in plugins)
        {
            if (pluginSearch.Length > 0 && !p.Name.Contains(pluginSearch, StringComparison.OrdinalIgnoreCase)) continue;
            if (hideIdlePlugins && p.TotalAvg < 0.01) continue;
            if (hideSelf && p.IsSelf) continue;
            pluginBuf.Add(p);
        }

        var flags = ImGuiTableFlags.ScrollY | ImGuiTableFlags.RowBg | ImGuiTableFlags.BordersInnerV |
                    ImGuiTableFlags.SizingStretchProp | ImGuiTableFlags.Sortable | ImGuiTableFlags.Resizable |
                    ImGuiTableFlags.Hideable | ImGuiTableFlags.Reorderable;
        if (!ImGui.BeginTable("##hdbgPlugins", 10, flags, ScrollTableSize())) return;

        ImGui.TableSetupScrollFreeze(0, 1);
        ImGui.TableSetupColumn("Plugin",   ImGuiTableColumnFlags.WidthStretch | ImGuiTableColumnFlags.NoHide, 3f);
        ImGui.TableSetupColumn("Frame%",   ImGuiTableColumnFlags.WidthStretch | ImGuiTableColumnFlags.PreferSortDescending, 0.8f);
        ImGui.TableSetupColumn("Total ms", ImGuiTableColumnFlags.WidthStretch | ImGuiTableColumnFlags.DefaultSort | ImGuiTableColumnFlags.PreferSortDescending, 0.9f);
        ImGui.TableSetupColumn("Draw",     ImGuiTableColumnFlags.WidthStretch | ImGuiTableColumnFlags.PreferSortDescending, 0.8f);
        ImGui.TableSetupColumn("Update",   ImGuiTableColumnFlags.WidthStretch | ImGuiTableColumnFlags.PreferSortDescending, 0.8f);
        ImGui.TableSetupColumn("Peak",     ImGuiTableColumnFlags.WidthStretch | ImGuiTableColumnFlags.PreferSortDescending, 0.8f);
        ImGui.TableSetupColumn("Hooks",    ImGuiTableColumnFlags.WidthStretch | ImGuiTableColumnFlags.PreferSortDescending, 0.6f);
        ImGui.TableSetupColumn("Textures", ImGuiTableColumnFlags.WidthStretch | ImGuiTableColumnFlags.PreferSortDescending, 1f);
        ImGui.TableSetupColumn("Trend",    ImGuiTableColumnFlags.WidthStretch | ImGuiTableColumnFlags.PreferSortDescending, 1.1f);
        ImGui.TableSetupColumn("GPU",      ImGuiTableColumnFlags.WidthStretch | ImGuiTableColumnFlags.PreferSortDescending, 0.9f);

        // Manual header row so each header can carry a tooltip with that column's totals
        var hoveredHeader = -1;
        using (Styles.TableHeader())
        {
            ImGui.TableNextRow(ImGuiTableRowFlags.Headers);
            for (var i = 0; i <= PCGpu; i++)
            {
                if (!ImGui.TableSetColumnIndex(i)) continue;
                ImGui.TableHeader(ImGui.TableGetColumnName(i));
                if (ImGui.IsItemHovered()) hoveredHeader = i;
            }
        }
        // After the header colours are popped, so the tooltip body is not all gold
        if (hoveredHeader >= 0) HeaderTooltip(hoveredHeader, ComputeTotals(plugins, frameMs));

        var specs = ImGui.TableGetSortSpecs();
        int col = PCTotal; var asc = false;
        if (!specs.IsNull && specs.SpecsCount > 0)
        {
            col = specs.Specs.ColumnIndex;
            asc = specs.Specs.SortDirection == ImGuiSortDirection.Ascending;
        }
        pluginBuf.Sort((a, b) =>
        {
            var c = col switch
            {
                PCName   => string.Compare(a.Name, b.Name, StringComparison.OrdinalIgnoreCase),
                PCDraw   => Nz(a.DrawAvg).CompareTo(Nz(b.DrawAvg)),
                PCUpdate => Nz(a.UpdAvg).CompareTo(Nz(b.UpdAvg)),
                PCPeak   => a.Peak.CompareTo(b.Peak),
                PCHooks  => a.Hooks.CompareTo(b.Hooks),
                PCTex    => a.TexBytes.CompareTo(b.TexBytes),
                PCTrend  => a.TexGrowth.CompareTo(b.TexGrowth),
                PCGpu    => GpuRank(a).CompareTo(GpuRank(b)),
                _        => a.TotalAvg.CompareTo(b.TotalAvg),
            };
            return asc ? c : -c;
        });

        foreach (var p in pluginBuf)
        {
            ImGui.TableNextRow();
            var hovered = false;

            if (ImGui.TableSetColumnIndex(PCName))
            {
                var nameCol = p.IsSelf ? Theme.ColGold : p.IsDalamud ? Theme.ColWhiteDim : Theme.ColWhite;
                Ui.ColoredText(nameCol, p.IsDev ? $"{p.Name} [dev]" : p.Name);
                hovered |= ImGui.IsItemHovered();
                if (p.LeakedStacks > 0)
                {
                    ImGui.SameLine();
                    Ui.RedText("!");
                    Ui.TooltipOnHover($"Leaked {p.LeakedStacks} ImGui style/colour/font pushes.");
                }
            }

            if (ImGui.TableSetColumnIndex(PCFrame))
            {
                var pct = frameMs > 0 ? p.TotalAvg / frameMs * 100 : 0;
                MsColored($"{pct:F1}%", pct, 5, 15);
            }
            if (ImGui.TableSetColumnIndex(PCTotal))  MsColored(p.TotalAvg.ToString("F3"), p.TotalAvg, 0.5, 2);
            if (ImGui.TableSetColumnIndex(PCDraw))   MsCell(p.DrawAvg);
            if (ImGui.TableSetColumnIndex(PCUpdate)) MsCell(p.UpdAvg);
            if (ImGui.TableSetColumnIndex(PCPeak))   MsColored(p.Peak > 0 ? p.Peak.ToString("F2") : "-", p.Peak, 5, 16.6);
            if (ImGui.TableSetColumnIndex(PCHooks))
            {
                if (p.Hooks > 0) ImGui.TextUnformatted(p.Hooks.ToString()); else Ui.DimmedText("-");
            }
            if (ImGui.TableSetColumnIndex(PCTex))
            {
                if (p.TexCount > 0) ImGui.TextUnformatted($"{Bytes(p.TexBytes)} ({p.TexCount})"); else Ui.DimmedText("-");
            }
            if (ImGui.TableSetColumnIndex(PCTrend)) DrawTrend(p);
            if (ImGui.TableSetColumnIndex(PCGpu))
            {
                if (p.GpuHooks.Length > 0)      Ui.ColoredText(Theme.ColOrange, "hooks D3D");
                else if (p.GpuTypes.Length > 0) Ui.GoldText("direct");
                else                            Ui.DimmedText("-");
                if (p.UsesGpu && ImGui.IsItemHovered()) GpuTooltip(p);
            }

            if (hovered) PluginTooltip(p);
        }

        ImGui.EndTable();
    }

    // Totals across every loaded plugin (not just the filtered rows), for the column header tooltips
    private readonly record struct PluginTotals(int Loaded, int Installed, int Dev, double Frame, double Draw, double Update,
                                                string? PeakName, double Peak, int Hooks, int TexCount, long TexBytes, long TexGrowth,
                                                int GpuHooking, int GpuDirect);

    private PluginTotals ComputeTotals(List<PluginStatRow> plugins, double frameMs)
    {
        int loaded = 0, dev = 0, hooks = 0, texCount = 0, gpuHooking = 0, gpuDirect = 0;
        double total = 0, draw = 0, upd = 0, peak = 0;
        long texBytes = 0, growth = 0;
        string? peakName = null;
        foreach (var p in plugins)
        {
            if (p.IsDalamud) continue;
            loaded++;
            if (p.IsDev) dev++;
            total += p.TotalAvg;
            draw  += Nz(p.DrawAvg);
            upd   += Nz(p.UpdAvg);
            hooks += p.Hooks;
            texCount += p.TexCount;
            texBytes += p.TexBytes;
            growth   += p.TexGrowth;
            if (p.Peak > peak) { peak = p.Peak; peakName = p.Name; }
            if (p.GpuHooks.Length > 0) gpuHooking++;
            else if (p.GpuTypes.Length > 0) gpuDirect++;
        }
        var framePct = frameMs > 0 ? total / frameMs * 100 : 0;
        return new PluginTotals(loaded, Math.Max(handler.InstalledCount, loaded), dev, framePct, draw, upd,
                                peakName, peak, hooks, texCount, texBytes, growth, gpuHooking, gpuDirect);
    }

    // Header tooltip: the totals for that column in the accent colour, then what the column means
    private static void HeaderTooltip(int column, in PluginTotals t)
    {
        var (summary, desc) = column switch
        {
            PCName   => ($"{t.Loaded} of {t.Installed} plugins loaded" + (t.Dev > 0 ? $", {t.Dev} dev" : ""),
                         "Names in gold are this plugin, which also draws this window."),
            PCFrame  => ($"All plugins: {t.Frame:F1}% of the frame",
                         "Share of the current frame time each plugin spends drawing and updating, averaged."),
            PCTotal  => ($"All plugins: {t.Draw + t.Update:F2} ms per frame",
                         "Average ms per frame: draw + all Framework.Update handlers."),
            PCDraw   => ($"All plugins: {t.Draw:F2} ms",
                         "Average ms per frame spent in the plugin's UI draw (last 100 frames)."),
            PCUpdate => ($"All plugins: {t.Update:F2} ms",
                         "Average ms per frame across the plugin's Framework.Update handlers."),
            PCPeak   => (t.PeakName != null ? $"Worst: {t.PeakName}, {t.Peak:F2} ms" : "No peaks yet",
                         "Worst single draw or update since the window opened or the last reset."),
            PCHooks  => ($"{t.Hooks} hooks across all plugins",
                         "Active function hooks the plugin has placed into the game."),
            PCTex    => ($"{Bytes(t.TexBytes)} in {t.TexCount} textures",
                         "Textures the plugin created and their estimated size. A shared texture counts for each owner."),
            PCTrend  => ($"All plugins: {(t.TexGrowth >= 0 ? "+" : "-")}{Bytes(Math.Abs(t.TexGrowth))} since the window opened",
                         "Texture memory while this window has been open, one point every 5 s. A line that only climbs is a leak."),
            PCGpu    => ($"{t.GpuHooking} hook D3D, {t.GpuDirect} use D3D directly",
                         "Plugins that reach the GPU outside Dalamud. \"hooks D3D\": hooks inside D3D11, DXGI or the GPU driver. " +
                         "\"direct\": its code uses D3D/DXGI interfaces, so it can create GPU memory that the Textures column never sees. " +
                         "Everything else only draws through Dalamud. Sort by this column for the list of suspects."),
            _        => ("", ""),
        };
        if (summary.Length == 0) return;

        ImGui.BeginTooltip();
        Ui.GoldText(summary);
        ImGui.PushTextWrapPos(ImGui.GetFontSize() * 24f);
        Ui.DimmedTextWrapped(desc);
        ImGui.PopTextWrapPos();
        ImGui.EndTooltip();
    }

    private static void DrawTrend(PluginStatRow p)
    {
        var data = p.TexTrend;
        if (data.Length < 2 || (data.Max() <= 0 && p.HookGrowth == 0))
        {
            Ui.DimmedText(data.Length < 2 ? "collecting..." : "-");
            return;
        }

        var growth = p.TexGrowth == 0 ? "flat" : (p.TexGrowth > 0 ? "+" : "-") + Bytes(Math.Abs(p.TexGrowth));
        if (p.HookGrowth != 0) growth += $"  {p.HookGrowth:+#;-#} hooks";

        float lo = data.Min(), hi = data.Max();
        var pad = Math.Max(0.5f, (hi - lo) * 0.2f);
        using (ImRaii.PushColor(ImGuiCol.PlotLines, Theme.ColPlot).Push(ImGuiCol.FrameBg, Vector4.Zero))
        {
            ImGui.PlotLines($"##trend{p.InternalName}", data, data.Length, growth, Math.Max(0, lo - pad), hi + pad,
                            new Vector2(ImGui.GetContentRegionAvail().X, ImGui.GetTextLineHeight()));
        }
    }

    private static int GpuRank(PluginStatRow p) => p.GpuHooks.Length > 0 ? 2 : p.GpuTypes.Length > 0 ? 1 : 0;

    private static void GpuTooltip(PluginStatRow p)
    {
        ImGui.BeginTooltip();
        Ui.GoldText(p.Name);
        if (p.GpuHooks.Length > 0)
        {
            Ui.DimmedText("Hooks inside");
            foreach (var h in p.GpuHooks) ImGui.TextUnformatted($"  {h}");
        }
        if (p.GpuTypes.Length > 0)
        {
            Ui.DimmedText("Uses");
            foreach (var t in p.GpuTypes.Take(12)) ImGui.TextUnformatted($"  {t}");
            if (p.GpuTypes.Length > 12) Ui.DimmedText($"  ...and {p.GpuTypes.Length - 12} more");
        }
        ImGui.EndTooltip();
    }

    private static void PluginTooltip(PluginStatRow p)
    {
        ImGui.BeginTooltip();
        Ui.GoldText(p.Name);
        if (p.IsSelf)
            Ui.DimmedText("This is the plugin drawing this window, so its draw time includes hdebug itself.\n" +
                              "It looks busier here than it is with the window closed.");
        if (!double.IsNaN(p.DrawAvg))
            ImGui.TextUnformatted($"Draw     last {p.DrawLast:F3}  avg {p.DrawAvg:F3}  max {p.DrawMax:F2} ms");
        if (!double.IsNaN(p.UpdAvg))
            ImGui.TextUnformatted($"Update   last {p.UpdLast:F3}  avg {p.UpdAvg:F3}  max {p.UpdMax:F2} ms");
        if (!double.IsNaN(p.CapWaitAvg) && p.CapWaitAvg >= 0.005)
        {
            ImGui.TextUnformatted($"FPS cap  idle avg {p.CapWaitAvg:F3}  max {p.CapWaitMax:F2} ms");
            Ui.DimmedText("The frame limiter waiting for the next frame; left out of Update and Total.");
        }
        if (p.Handlers.Count > 0)
        {
            ImGui.Spacing();
            Ui.DimmedText("Update handlers (avg / max ms)");
            foreach (var (name, avg, max) in p.Handlers.Take(12))
                ImGui.TextUnformatted($"  {avg,7:F3} / {max,6:F2}  {ShortHandler(name)}");
            if (p.Handlers.Count > 12) Ui.DimmedText($"  ...and {p.Handlers.Count - 12} more");
        }
        ImGui.EndTooltip();
    }

    // "Some.Long.Namespace.Type+<>c::<Ctor>b__12_0" -> "Type+<>c::<Ctor>b__12_0"
    private static string ShortHandler(string key)
    {
        var sep    = key.LastIndexOf("::", StringComparison.Ordinal);
        var type   = sep > 0 ? key[..sep] : key;
        var plus   = type.IndexOf('+');
        var nsPart = plus >= 0 ? type[..plus] : type;
        var dot    = nsPart.LastIndexOf('.');
        return dot >= 0 ? key[(dot + 1)..] : key;
    }

    private static double Nz(double v) => double.IsNaN(v) ? 0 : v;

    private static void MsCell(double ms)
    {
        if (double.IsNaN(ms)) { Ui.DimmedText("-"); return; }
        MsColored(ms.ToString("F3"), ms, 0.5, 2);
    }

    private static void MsColored(string text, double v, double warn, double bad)
    {
        if (v >= bad)        Ui.RedText(text);
        else if (v >= warn)  Ui.GoldText(text);
        else if (v < 0.005)  Ui.DimmedText(text);
        else                 ImGui.TextUnformatted(text);
    }
}
