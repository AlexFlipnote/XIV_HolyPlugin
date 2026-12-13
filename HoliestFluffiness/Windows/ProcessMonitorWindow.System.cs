using System;
using System.Linq;
using System.Numerics;
using Dalamud.Bindings.ImGui;
using Dalamud.Interface.Utility.Raii;
using Dalamud.Interface.Utility;

namespace HoliestFluffiness.Windows;

public sealed partial class ProcessMonitorWindow
{
    // ---------------------------------------------------------------- injected DLLs

    private void DrawInjected()
    {
        var mods = handler.Modules;
        if (mods.Count == 0) { Ui.DimmedText("Scanning loaded DLLs..."); return; }

        Ui.DimmedTextWrapped("Native DLLs inside the game that are not Windows, the game, Dalamud or a plugin. " +
                                 "CPU is what threads started by that DLL use; hooks running on the game's own threads (most overlays) " +
                                 "show up as main-thread time instead, so test by turning an overlay off.");

        var flags = ImGuiTableFlags.ScrollY | ImGuiTableFlags.RowBg | ImGuiTableFlags.BordersInnerV |
                    ImGuiTableFlags.SizingStretchProp | ImGuiTableFlags.Resizable;
        if (!ImGui.BeginTable("##hdbgInjected", 5, flags, ScrollTableSize())) return;

        ImGui.TableSetupScrollFreeze(0, 1);
        ImGui.TableSetupColumn("Name",     ImGuiTableColumnFlags.WidthStretch, 2.2f);
        ImGui.TableSetupColumn("Kind",     ImGuiTableColumnFlags.WidthStretch, 1f);
        ImGui.TableSetupColumn("CPU%",     ImGuiTableColumnFlags.WidthStretch, 0.6f);
        ImGui.TableSetupColumn("Company",  ImGuiTableColumnFlags.WidthStretch, 1.4f);
        ImGui.TableSetupColumn("File",     ImGuiTableColumnFlags.WidthStretch, 1.4f);
        Styles.TableHeadersRow();

        // Things worth suspecting first, then whatever burns the most CPU
        foreach (var mod in mods.OrderBy(m => KindRank(m.Category)).ThenByDescending(m => m.CpuPct).ThenBy(m => m.Label))
        {
            ImGui.TableNextRow();
            ImGui.TableSetColumnIndex(0);
            if (KindRank(mod.Category) < 4) Ui.GoldText(mod.Label); else ImGui.TextUnformatted(mod.Label);
            if (ImGui.IsItemHovered())
            {
                ImGui.BeginTooltip();
                Ui.GoldText(mod.Label);
                ImGui.TextUnformatted(mod.Path);
                if (mod.Product.Length > 0) Ui.DimmedText(mod.Product);
                Ui.DimmedText($"{Bytes(mod.Size)} mapped, {mod.Threads} thread(s) started here");
                ImGui.EndTooltip();
            }

            ImGui.TableSetColumnIndex(1);
            Ui.DimmedText(mod.Category);
            ImGui.TableSetColumnIndex(2);
            if (mod.Threads > 0) MsColored($"{mod.CpuPct:F1}", mod.CpuPct, 10, 50); else Ui.DimmedText("-");
            ImGui.TableSetColumnIndex(3);
            Ui.DimmedText(mod.Company.Length > 0 ? mod.Company : "-");
            ImGui.TableSetColumnIndex(4);
            Ui.DimmedText(mod.FileName);
        }
        ImGui.EndTable();
    }

    private static int KindRank(string category) => category switch
    {
        "Post-processing" => 0,
        "Overlay"         => 1,
        "Capture"         => 2,
        "Audio"           => 3,
        "Other"           => 4,
        "Driver"          => 5,
        _                 => 6,
    };

    // ---------------------------------------------------------------- network

    private void DrawIo()
    {
        var m = handler.Memory;
        if (m == null) { Ui.DimmedText("Sampling..."); return; }

        Ui.GoldText($"Disk / file  read {Bytes((long)m.IoReadPerSec)}/s   write {Bytes((long)m.IoWritePerSec)}/s");
        Ui.DimmedTextWrapped("Everything the game process reads and writes, including Penumbra mods and plugin files. " +
                                 "Hitches that line up with read bursts are loading, not CPU.");
        Chart("Read (MB/s)",  handler.IoReadHistory);
        Chart("Write (MB/s)", handler.IoWriteHistory);

        ImGui.Spacing();
        ImGui.Separator();
        ImGui.Spacing();
        DrawNetwork();
    }

    private void DrawNetwork()
    {
        var net = handler.Network;
        if (net == null) { Ui.DimmedText("Sampling network..."); return; }

        Ui.GoldText($"System  down {Bytes((long)net.SysDown)}/s   up {Bytes((long)net.SysUp)}/s");
        if (!double.IsNaN(net.GameDown))
        {
            ImGui.SameLine();
            ImGui.TextUnformatted($"   Game  down {Bytes((long)net.GameDown)}/s   up {Bytes((long)net.GameUp)}/s");
        }
        if (!net.PerConnAvailable)
            Ui.DimmedTextWrapped("Windows only gives traffic per connection to programs running as administrator, so the game's own " +
                                     "up/down is not available here. The connection list and system totals still work.");

        Chart("Down (KB/s, whole system)", handler.NetDownHistory);
        Chart("Up (KB/s, whole system)",   handler.NetUpHistory);

        var flags = ImGuiTableFlags.ScrollY | ImGuiTableFlags.RowBg | ImGuiTableFlags.BordersInnerV |
                    ImGuiTableFlags.SizingStretchProp | ImGuiTableFlags.Resizable;
        if (!ImGui.BeginTable("##hdbgNet", 6, flags, ScrollTableSize())) return;

        ImGui.TableSetupScrollFreeze(0, 1);
        ImGui.TableSetupColumn("Remote", ImGuiTableColumnFlags.WidthStretch, 2f);
        ImGui.TableSetupColumn("Port",   ImGuiTableColumnFlags.WidthStretch, 0.6f);
        ImGui.TableSetupColumn("Kind",   ImGuiTableColumnFlags.WidthStretch, 1f);
        ImGui.TableSetupColumn("State",  ImGuiTableColumnFlags.WidthStretch, 0.9f);
        ImGui.TableSetupColumn("Down/s", ImGuiTableColumnFlags.WidthStretch, 0.8f);
        ImGui.TableSetupColumn("Up/s",   ImGuiTableColumnFlags.WidthStretch, 0.8f);
        Styles.TableHeadersRow();

        foreach (var c in net.Conns.OrderBy(c => c.Hint.StartsWith("Game", StringComparison.Ordinal) ? 0 : 1)
                                   .ThenBy(c => c.State == "Established" ? 0 : 1)
                                   .ThenByDescending(c => double.IsNaN(c.InPerSec) ? 0 : c.InPerSec))
        {
            ImGui.TableNextRow();
            ImGui.TableSetColumnIndex(0);
            ImGui.TextUnformatted(c.Remote);
            ImGui.TableSetColumnIndex(1);
            Ui.DimmedText(c.RemotePort.ToString());
            ImGui.TableSetColumnIndex(2);
            if (c.Hint.StartsWith("Game", StringComparison.Ordinal)) Ui.GoldText(c.Hint);
            else Ui.DimmedText(c.Hint.Length > 0 ? c.Hint : "-");
            ImGui.TableSetColumnIndex(3);
            Ui.DimmedText(c.State);
            ImGui.TableSetColumnIndex(4);
            Ui.DimmedText(double.IsNaN(c.InPerSec) ? "-" : $"{Bytes((long)c.InPerSec)}");
            ImGui.TableSetColumnIndex(5);
            Ui.DimmedText(double.IsNaN(c.OutPerSec) ? "-" : $"{Bytes((long)c.OutPerSec)}");
        }
        ImGui.EndTable();
    }

    // ---------------------------------------------------------------- memory

    private void DrawMemory()
    {
        var m = handler.Memory;
        if (m == null) { Ui.DimmedText("Sampling memory..."); return; }

        var flags = ImGuiTableFlags.SizingStretchSame;
        if (ImGui.BeginTable("##hdbgMem", 4, flags))
        {
            Stat("Private",    Bytes(m.PrivateBytes), "Memory committed to the game process. This is the number that grows with leaks.");
            Stat("Working set", Bytes(m.WorkingSet),  "Physical RAM the process currently has paged in.");
            Stat(".NET heap",  Bytes(m.GcHeap),       "Managed heap shared by Dalamud and every plugin.");
            Stat("GC committed", Bytes(m.GcCommitted), "Memory the .NET runtime has reserved for the heap.");

            Stat("Alloc rate", $"{Bytes((long)m.AllocPerSec)}/s", "How fast Dalamud and plugins allocate managed memory. High values cause GC stutter.");
            Stat("GC/s",       $"{m.Gen0PerSec:F1} / {m.Gen1PerSec:F1} / {m.Gen2PerSec:F2}", "Gen0 / Gen1 / Gen2 collections per second. Frequent Gen2 means something holds a lot of memory and churns.");
            Stat("GC pause",   $"{m.GcPausePct:F2}%", "Share of time the runtime paused threads for garbage collection.");
            Stat("Fragmented", Bytes(m.GcFragmented), "Free space stuck between live objects in the managed heap.");

            Stat("Textures",   $"{Bytes(m.TexBytes)} ({m.TexCount})", "Textures created through Dalamud by plugins. Estimated, and mostly VRAM.");
            Stat("Handles",    m.Handles.ToString("N0"), "Open OS handles. A steadily climbing count is a leak.");
            Stat("Threads",    m.ThreadCount.ToString(), "OS threads in the game process.");
            Stat("Gen2 total", m.Gen2Total.ToString("N0"), "Full collections since the game started.");
            ImGui.EndTable();
        }

        ImGui.Spacing();
        Chart("Private memory (MB)", handler.PrivateHistory);
        Chart(".NET heap (MB)",      handler.HeapHistory);
        Chart("CPU (% of all cores)", handler.CpuHistory, 0, 100);

        ImGui.Spacing();
        Ui.DimmedTextWrapped("Plugins share one .NET heap and one process, so memory cannot be split per plugin. " +
                                 "To find a leak, watch Private and .NET heap for a few minutes, then disable suspects one at a time " +
                                 "and see which one stops the climb. Per-plugin texture memory is in the Plugins tab.");
    }

    private static void Stat(string label, string value, string tip)
    {
        ImGui.TableNextColumn();
        Ui.DimmedText(label);
        Ui.TooltipOnHover(tip);
        Ui.GoldText(value);
        Ui.TooltipOnHover(tip);
    }

    private static void Chart(string label, float[] data, float min = float.NaN, float max = float.NaN)
    {
        if (data.Length < 2) return;
        float lo = data.Min(), hi = data.Max();
        var pad = Math.Max(1f, (hi - lo) * 0.15f);
        if (float.IsNaN(min)) min = Math.Max(0, lo - pad);
        if (float.IsNaN(max)) max = hi + pad;

        Ui.DimmedText(label);
        var last = $"{data[^1]:F0}  (min {lo:F0}, max {hi:F0})";
        Ui.SameLineRight(last);
        ImGui.TextUnformatted(last);

        using (ImRaii.PushColor(ImGuiCol.PlotLines, Theme.ColPlot))
        {
            ImGui.PlotLines($"##{label}", data, data.Length, "", min, max, new Vector2(ImGui.GetContentRegionAvail().X, 50 * ImGuiHelpers.GlobalScale));
        }
    }

    private static string Bytes(long b) => TextFormat.Bytes(b);
}
