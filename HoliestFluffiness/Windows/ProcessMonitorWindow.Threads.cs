using System;
using System.Linq;
using System.Numerics;
using Dalamud.Bindings.ImGui;
using Dalamud.Interface.Utility.Raii;
using Dalamud.Interface.Utility;
using HoliestFluffiness.Handlers;

namespace HoliestFluffiness.Windows;

public sealed partial class ProcessMonitorWindow
{
    // ---------------------------------------------------------------- threads

    private void DrawThreads()
    {
        var threads = handler.Threads;
        if (threads.Count == 0) { Ui.DimmedText("Sampling threads..."); return; }

        using (Styles.GoldCheckbox())
        {
            if (ImGui.Checkbox("Hide idle", ref hideIdleThreads)) { config.HdebugHideIdleThreads = hideIdleThreads; config.Save(); }
        }
        ImGui.SameLine();
        Ui.DimmedText($"{threads.Count} threads, 100% = one full core");

        threadBuf.Clear();
        foreach (var t in threads)
            if (!hideIdleThreads || t.CpuPct >= 0.1 || t.IsMain) threadBuf.Add(t);

        var flags = ImGuiTableFlags.ScrollY | ConfigTable.Lines | ImGuiTableFlags.PadOuterX |
                    ImGuiTableFlags.SizingStretchProp | ImGuiTableFlags.Sortable | ImGuiTableFlags.Resizable;
        if (!ImGui.BeginTable("##hdbgThreads", 5, flags, ScrollTableSize())) return;

        ImGui.TableSetupScrollFreeze(0, 1);
        ImGui.TableSetupColumn("TID",      ImGuiTableColumnFlags.WidthStretch, 0.6f);
        ImGui.TableSetupColumn("Name",     ImGuiTableColumnFlags.WidthStretch, 2.2f);
        ImGui.TableSetupColumn("Start",    ImGuiTableColumnFlags.WidthStretch, 2.2f);
        ImGui.TableSetupColumn("CPU%",     ImGuiTableColumnFlags.WidthStretch | ImGuiTableColumnFlags.DefaultSort | ImGuiTableColumnFlags.PreferSortDescending, 0.7f);
        ImGui.TableSetupColumn("CPU time", ImGuiTableColumnFlags.WidthStretch | ImGuiTableColumnFlags.PreferSortDescending, 0.9f);

        Styles.TableHeadersRow();

        var specs = ImGui.TableGetSortSpecs();
        int col = TCCpu; var asc = false;
        if (!specs.IsNull && specs.SpecsCount > 0)
        {
            col = specs.Specs.ColumnIndex;
            asc = specs.Specs.SortDirection == ImGuiSortDirection.Ascending;
        }
        threadBuf.Sort((a, b) =>
        {
            var c = col switch
            {
                TCTid   => a.Tid.CompareTo(b.Tid),
                TCName  => string.Compare(a.Name, b.Name, StringComparison.OrdinalIgnoreCase),
                TCStart => string.Compare(a.Module, b.Module, StringComparison.OrdinalIgnoreCase),
                TCTime  => a.CpuTotal.CompareTo(b.CpuTotal),
                _       => a.CpuPct.CompareTo(b.CpuPct),
            };
            return asc ? c : -c;
        });

        foreach (var t in threadBuf)
        {
            ImGui.TableNextRow();
            ConfigTable.HoverRow();
            ImGui.TableSetColumnIndex(TCTid);
            Ui.DimmedText(t.Tid.ToString());

            ImGui.TableSetColumnIndex(TCName);
            if (t.IsMain)             Ui.GoldText(t.Name);
            else if (t.Name.Length > 0) ImGui.TextUnformatted(t.Name);
            else                      Ui.DimmedText("-");
            if (t.IsMain && ImGui.IsItemHovered())
                Ui.Tooltip("The game's main thread. Game logic, Dalamud, and every plugin's UI and Framework.Update run here,\nso its cost is broken down per plugin in the Plugins tab.");

            ImGui.TableSetColumnIndex(TCStart);
            Ui.DimmedText(t.Module);
            if (ImGui.IsItemHovered())
                Ui.Tooltip("Module the thread was started from. coreclr.dll is .NET (Dalamud or a plugin; check the name),\nffxiv_dx11.exe is the game, anything else is an injected DLL (ReShade, overlays, ...).");

            ImGui.TableSetColumnIndex(TCCpu);
            MsColored($"{t.CpuPct:F1}", t.CpuPct, 25, 75);

            ImGui.TableSetColumnIndex(TCTime);
            Ui.DimmedText(FormatCpuTime(t.CpuTotal));
        }

        ImGui.EndTable();
    }

    private static string FormatCpuTime(TimeSpan t) =>
        t.TotalHours >= 1 ? $"{(int)t.TotalHours}:{t.Minutes:D2}:{t.Seconds:D2}" : $"{t.Minutes}:{t.Seconds:D2}.{t.Milliseconds / 10:D2}";

    // ---------------------------------------------------------------- spikes

    private void DrawSpikes()
    {
        ImGui.SetNextItemWidth(170 * ImGuiHelpers.GlobalScale);
        using (Styles.GoldSlider())
        {
            ImGui.SliderFloat("##spikeThr", ref handler.SpikeThresholdMs, 10f, 200f, "over %.0f ms");
            // Save once the drag ends, not on every frame of it
            if (ImGui.IsItemDeactivatedAfterEdit()) { config.HdebugSpikeThresholdMs = handler.SpikeThresholdMs; config.Save(); }
        }
        ImGui.SameLine();
        using (Styles.GoldCheckbox())
        {
            if (ImGui.Checkbox("Ignore loading screens", ref handler.IgnoreLoading)) { config.HdebugIgnoreLoading = handler.IgnoreLoading; config.Save(); }
        }
        ImGui.SameLine();
        using (Styles.GreyButton())
        {
            if (ImGui.Button("Clear")) handler.ClearSpikes();
        }

        var typical = handler.TypicalFrameMs();
        Ui.DimmedTextWrapped($"A spike is a frame over {handler.SpikeThresholdMs:F0} ms that is also at least twice the typical frame " +
                                 $"({typical:F1} ms right now). Hover a spike for the full breakdown.");

        var ft = handler.FrameTimes();
        if (ft.Length > 1)
        {
            var max = Math.Max(handler.SpikeThresholdMs * 1.5f, ft.Max() * 1.1f);
            using (ImRaii.PushColor(ImGuiCol.PlotLines, Theme.ColPlot))
            {
                ImGui.PlotLines("##frametimes", ft, ft.Length, "", 0f, max, new Vector2(ImGui.GetContentRegionAvail().X, 60 * ImGuiHelpers.GlobalScale));
            }
            var min = ImGui.GetItemRectMin();
            var mx  = ImGui.GetItemRectMax();
            var y   = mx.Y - (mx.Y - min.Y) * (handler.SpikeThresholdMs / max);
            ImGui.GetWindowDrawList().AddLine(new Vector2(min.X, y), new Vector2(mx.X, y), ImGui.GetColorU32(Theme.ColRed with { W = 0.6f }));
        }

        var spikes = handler.Spikes;
        if (spikes.Count == 0)
        {
            ImGui.Spacing();
            Ui.DimmedText("No spikes caught yet. Leave this open while you play.");
            return;
        }

        var flags = ImGuiTableFlags.ScrollY | ConfigTable.Lines | ImGuiTableFlags.PadOuterX |
                    ImGuiTableFlags.SizingStretchProp | ImGuiTableFlags.Resizable;
        if (!ImGui.BeginTable("##hdbgSpikes", 5, flags, ScrollTableSize())) return;

        ImGui.TableSetupScrollFreeze(0, 1);
        ImGui.TableSetupColumn("Time",          ImGuiTableColumnFlags.WidthStretch, 0.8f);
        ImGui.TableSetupColumn("Frame",         ImGuiTableColumnFlags.WidthStretch, 0.7f);
        ImGui.TableSetupColumn("Plugins",       ImGuiTableColumnFlags.WidthStretch, 0.7f);
        ImGui.TableSetupColumn("Game / other",  ImGuiTableColumnFlags.WidthStretch, 0.8f);
        ImGui.TableSetupColumn("Biggest cause", ImGuiTableColumnFlags.WidthStretch, 2.4f);
        Styles.TableHeadersRow();

        using (ImRaii.PushColor(ImGuiCol.HeaderHovered, Styles.Themed(Theme.ColGoldSub, ImGuiCol.HeaderHovered)).Push(ImGuiCol.HeaderActive,  Styles.Themed(Theme.ColGoldMid, ImGuiCol.HeaderActive)))
        {
            for (var i = 0; i < spikes.Count; i++)
            {
                var sp = spikes[i];
                ImGui.TableNextRow();
                ConfigTable.HoverRow();
                ImGui.TableSetColumnIndex(0);
                ImGui.Selectable($"{sp.Time:HH:mm:ss}##spike{i}", false, ImGuiSelectableFlags.SpanAllColumns);
                var hovered = ImGui.IsItemHovered();

                ImGui.TableSetColumnIndex(1);
                MsColored($"{sp.FrameMs:F1} ms", sp.FrameMs, 33, 100);
                ImGui.TableSetColumnIndex(2);
                MsColored($"{sp.PluginsMs:F1} ms", sp.PluginsMs, 5, 16);
                ImGui.TableSetColumnIndex(3);
                Ui.DimmedText($"{sp.OtherMs:F1} ms");

                ImGui.TableSetColumnIndex(4);
                var top = sp.Plugins.Count > 0 ? sp.Plugins[0] : default;
                var topMs = top.Name != null ? top.Draw + top.Upd : 0;
                if (sp.CapWaitMs > topMs && sp.CapWaitMs > sp.OtherMs)
                    Ui.DimmedText($"FPS cap idle {sp.CapWaitMs:F1} ms (lower cap, not load)");
                else if (sp.OtherMs > topMs)
                    Ui.DimmedText("Game, GPU or Dalamud (not a plugin)");
                else
                    ImGui.TextUnformatted($"{top.Name}  {topMs:F1} ms ({(top.Draw >= top.Upd ? "draw" : "update")})");

                if (hovered) SpikeTooltip(sp);
            }
        }
        ImGui.EndTable();
    }

    private static void SpikeTooltip(SpikeRecord sp)
    {
        ImGui.BeginTooltip();
        Ui.GoldText($"{sp.FrameMs:F1} ms frame at {sp.Time:HH:mm:ss}  (typical {sp.TypicalMs:F1} ms)");
        ImGui.TextUnformatted($"Plugins {sp.PluginsMs:F2} ms   game, GPU wait and Dalamud {sp.OtherMs:F2} ms" +
                              (sp.CapWaitMs >= 0.05 ? $"   FPS cap idle {sp.CapWaitMs:F2} ms" : ""));
        if (sp.Plugins.Count > 0)
        {
            ImGui.Spacing();
            Ui.DimmedText("   draw   update  plugin");
            foreach (var (name, draw, upd) in sp.Plugins.Take(10))
                ImGui.TextUnformatted($"{draw,7:F2} {upd,8:F2}  {name}");
        }
        if (sp.TopHandler != null)
        {
            ImGui.Spacing();
            Ui.DimmedText($"Slowest update handler: {ShortHandler(sp.TopHandler)} ({sp.TopHandlerMs:F2} ms)");
        }
        ImGui.EndTooltip();
    }
}
