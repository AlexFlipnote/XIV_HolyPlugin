using System;
using System.Linq;
using System.Numerics;
using Dalamud.Bindings.ImGui;
using Dalamud.Interface;
using Dalamud.Interface.Utility.Raii;
using Dalamud.Interface.Utility;
using HoliestFluffiness.Handlers;

namespace HoliestFluffiness.Windows;

public sealed partial class ProcessMonitorWindow
{
    // ---------------------------------------------------------------- header meters

    private void DrawMeters()
    {
        var m       = handler.Memory;
        var fps     = ImGui.GetIO().Framerate;
        var frameMs = fps > 0 ? 1000.0 / fps : 0;
        var plugMs  = handler.Plugins.Sum(p => p.TotalAvg);

        // The header is a fixed set of rows from the first frame on: placeholders before the first
        // sample, "unavailable" when a source is missing, so nothing below it ever jumps.
        var verdict = m != null ? Verdict(m) : default;
        string? Tag(string kind) => verdict.Kind == kind ? "bottleneck" : null;
        string? Tip(string kind) => verdict.Kind == kind ? verdict.Text : null;

        if (m == null)
        {
            Meter("CPU",  0, "sampling...");
            Meter("Mem",  0, "sampling...");
            Meter("GPU",  0, "sampling...");
            Meter("VRAM", 0, "sampling...");
        }
        else
        {
            var cpuCores = m.ProcCpuPct / 100.0 * m.Cores;
            Meter("CPU", m.ProcCpuPct / 100.0,
                  $"{m.ProcCpuPct:F1}%  ({cpuCores:F1} of {m.Cores} cores)   main thread {m.MainThreadPct:F0}%",
                  tag: Tag("CPU"), tip: Tip("CPU"));

            var used = m.SysTotal - m.SysAvail;
            Meter("Mem", m.SysTotal > 0 ? (double)used / m.SysTotal : 0,
                  $"game {Bytes(m.PrivateBytes)}   system {Bytes(used)} / {Bytes(m.SysTotal)}",
                  m.SysTotal > 0 ? (double)m.PrivateBytes / m.SysTotal : 0,
                  verdict.Kind == "Leak" ? "pool leak" : null, Tip("Leak"));

            if (!double.IsNaN(m.GpuTotalPct))
            {
                var eng = m.GpuEngine is "" or "3D" ? "" : $" ({m.GpuEngine})";
                Meter("GPU", Math.Max(m.GpuTotalPct, m.GpuPct) / 100.0,
                      $"game {m.GpuPct:F0}%{eng}   all apps {m.GpuTotalPct:F0}%",
                      m.GpuPct / 100.0, Tag("GPU"), Tip("GPU"));
            }
            else Meter("GPU", 0, "unavailable (no GPU performance counters)");

            if (m.VramUsage >= 0 && m.VramBudget > 0)
                Meter("VRAM", (double)m.VramUsage / m.VramBudget,
                      $"game {Bytes(m.VramUsage)} / {Bytes(m.VramBudget)} budget   {m.GpuName}",
                      tag: Tag("VRAM"), tip: Tip("VRAM"));
            else Meter("VRAM", 0, "unavailable");
        }

        var plugFrac = frameMs > 0 ? plugMs / frameMs : 0;
        var capMs    = handler.CapWaitMs;
        var capText  = capMs >= 0.05 ? $"   FPS cap idle {capMs:F2} ms" : "";
        Meter("Frm", plugFrac, $"plugins {plugMs:F2} ms of {frameMs:F1} ms{capText}   {FpsText()}",
              tip: capMs >= 0.05 ? "FPS cap idle is time the frame limiter spends waiting for the next frame.\n" +
                                   "It is not work and is left out of the plugin numbers." : null);

        InfoRow("Disk", m != null
            ? $"game read {Bytes((long)m.IoReadPerSec)}/s  write {Bytes((long)m.IoWritePerSec)}/s"
            : "sampling...");

        var net = handler.Network;
        var netText = net == null
            ? "sampling..."
            : $"system down {Bytes((long)net.SysDown)}/s  up {Bytes((long)net.SysUp)}/s" +
              (double.IsNaN(net.GameDown) ? "" : $"   game down {Bytes((long)net.GameDown)}/s  up {Bytes((long)net.GameUp)}/s");
        InfoRow("Net", netText);

        // Copy report, pinned to the right end of the Net row
        const string copyLabel = "Copy report";
        var pad  = new Vector2(12f, 3f) * ImGuiHelpers.GlobalScale;
        float btnW;
        using (ImRaii.PushStyle(ImGuiStyleVar.FramePadding, pad)) btnW = Widgets.ButtonWidth(copyLabel);
        ImGui.SameLine();
        var off = ImGui.GetContentRegionAvail().X - btnW - 4f * ImGuiHelpers.GlobalScale;
        if (off > 0) ImGui.SetCursorPosX(ImGui.GetCursorPosX() + off);
        // The button is 2 * pad.Y taller than the text row; lifting it by pad.Y centres it on that row
        ImGui.SetCursorPosY(ImGui.GetCursorPosY() - pad.Y);
        using (Styles.GoldButton())
        using (ImRaii.PushStyle(ImGuiStyleVar.FramePadding, pad))
        {
            if (Widgets.Button(FontAwesomeIcon.Copy, copyLabel))
            {
                ImGui.SetClipboardText(BuildReport());
                Toasts.Show("hdebug", "Report copied to clipboard", Toasts.ShortSec);
            }
        }
        if (ImGui.IsItemHovered())
            Ui.Tooltip("Copies a text summary (FPS, plugins, spikes, CPU/GPU/VRAM, memory) ready to paste into Discord.");
    }

    // Same shape before and after the first lows are ready, so the bar text does not reflow
    private string FpsText()
    {
        var s = handler.FpsStats;
        if (s.Frames < 10) return $"{ImGui.GetIO().Framerate:F0} fps   1% low -   0.1% low -";
        return $"{s.Avg:F0} fps   1% low {s.Low1:F0}   0.1% low {s.Low01:F0}";
    }

    // The worst current bottleneck, worst first. Shown as a tag on its bar (full text on hover)
    // rather than as its own line, so it never changes the header's height.
    private static (string? Kind, string? Text) Verdict(MemorySnapshot m)
    {
        if (m.VramUsage > 0 && m.VramBudget > 0 && m.VramUsage >= m.VramBudget * 0.95)
            return ("VRAM", $"VRAM full: the game uses {Bytes(m.VramUsage)} of its {Bytes(m.VramBudget)} budget, so textures spill into system RAM " +
                            "and cause stutter. Lower texture quality, ReShade effects or heavy Penumbra mods.");
        if (!double.IsNaN(m.GpuTotalPct) && m.GpuTotalPct >= 90)
        {
            var other = m.GpuTotalPct - m.GpuPct >= 20 ? $" Other apps use {m.GpuTotalPct - m.GpuPct:F0}% of it." : "";
            return ("GPU", $"GPU bound: the GPU is at {m.GpuTotalPct:F0}%. Resolution, graphics settings and ReShade set your FPS, not plugins.{other}");
        }
        if (m.MainThreadPct >= 85)
            return ("CPU", $"CPU bound: the main thread is at {m.MainThreadPct:F0}% of a core. Game logic and plugins set your FPS; see the Plugins tab.");
        if (m.Leak is { PoolLeak: true } lk)
            return ("Leak", $"Kernel pool leak: the system kernel pool grows {Bytes((long)lk.SysPoolPerH)}/h while game memory is flat. " +
                            "It ends in out-of-memory crashes after enough hours. See the Memory tab.");
        return default;
    }

    // ---------------------------------------------------------------- report

    // Plain text in a code block so the columns survive a Discord paste
    private string BuildReport()
    {
        var sb  = new System.Text.StringBuilder();
        var m   = handler.Memory;
        var fps = handler.FpsStats;

        sb.AppendLine("```");
        sb.AppendLine($"hdebug report  {DateTime.Now:yyyy-MM-dd HH:mm}");
        sb.AppendLine();

        if (fps.Frames >= 10)
            sb.AppendLine($"FPS      avg {fps.Avg:F0}, 1% low {fps.Low1:F0}, 0.1% low {fps.Low01:F0}  (last {fps.Frames} frames)");
        var plugMs = handler.Plugins.Sum(p => p.TotalAvg);
        sb.AppendLine($"Plugins  {plugMs:F2} ms per frame in total");
        if (handler.CapWaitMs >= 0.05)
            sb.AppendLine($"FPS cap  {handler.CapWaitMs:F2} ms per frame idle, waiting for the next frame (not counted above)");

        if (m != null)
        {
            sb.AppendLine($"CPU      {m.ProcCpuPct:F1}% of {m.Cores} cores, main thread {m.MainThreadPct:F0}% of a core");
            if (!double.IsNaN(m.GpuTotalPct))
                sb.AppendLine($"GPU      game {m.GpuPct:F0}%, all apps {m.GpuTotalPct:F0}%{(m.GpuName.Length > 0 ? $"  ({m.GpuName})" : "")}");
            if (m.VramUsage >= 0 && m.VramBudget > 0)
                sb.AppendLine($"VRAM     {Bytes(m.VramUsage)} of {Bytes(m.VramBudget)} budget");
            sb.AppendLine($"Memory   game {Bytes(m.PrivateBytes)}, .NET heap {Bytes(m.GcHeap)}, system {Bytes(m.SysTotal - m.SysAvail)} / {Bytes(m.SysTotal)}");
            sb.AppendLine($"GC       {Bytes((long)m.AllocPerSec)}/s allocated, gen2 {m.Gen2PerSec:F2}/s, pause {m.GcPausePct:F2}%");
            if (m.SysPaged >= 0)
            {
                var rate = m.Leak is { SpanMin: >= 1 } lk
                    ? $", {(lk.SysPoolPerH >= 0 ? "+" : "-")}{Bytes((long)Math.Abs(lk.SysPoolPerH))}/h over {lk.SpanMin:F0} min, handles {lk.HandlesPerH:+0;-0}/h"
                    : "";
                sb.AppendLine($"Pool     system paged {Bytes(m.SysPaged)}, nonpaged {Bytes(m.SysNonPaged)}, commit {Bytes(m.CommitTotal)} / {Bytes(m.CommitLimit)}{rate}");
            }
            sb.AppendLine($"Disk     read {Bytes((long)m.IoReadPerSec)}/s, write {Bytes((long)m.IoWritePerSec)}/s");
            if (Verdict(m).Text is { } v) { sb.AppendLine(); sb.AppendLine(v); }
        }

        if (handler.ReflectionError != null)
        {
            sb.AppendLine();
            sb.AppendLine($"Plugin stats unavailable: {handler.ReflectionError}");
        }
        else
        {
            sb.AppendLine();
            sb.AppendLine("Top plugins (avg ms per frame)");
            sb.AppendLine("  total   draw    update  peak    hooks  textures         plugin");
            foreach (var p in handler.Plugins.OrderByDescending(p => p.TotalAvg).Take(12))
            {
                var tex = p.TexCount > 0 ? Bytes(p.TexBytes) : "-";
                if (p.TexGrowth > 0) tex += $" (+{Bytes(p.TexGrowth)})";
                var name = p.IsSelf ? $"{p.Name} (runs hdebug)" : p.Name;
                sb.AppendLine($"  {p.TotalAvg,6:F3}  {Nz(p.DrawAvg),6:F3}  {Nz(p.UpdAvg),6:F3}  {p.Peak,6:F2}  {p.Hooks,5}  {tex,-15}  {name}");
            }

            var gpu = handler.Plugins.Where(p => p.UsesGpu && !p.IsDalamud).OrderByDescending(p => p.GpuHooks.Length).ThenBy(p => p.Name).ToList();
            if (gpu.Count > 0)
            {
                sb.AppendLine();
                sb.AppendLine("GPU access outside Dalamud");
                foreach (var p in gpu)
                {
                    var how = p.GpuHooks.Length > 0 ? $"hooks {string.Join(", ", p.GpuHooks)}" : "direct";
                    var use = p.GpuTypes.Length > 0 ? $"  uses {string.Join(", ", p.GpuTypes.Take(4))}{(p.GpuTypes.Length > 4 ? ", ..." : "")}" : "";
                    sb.AppendLine($"  {p.Name}: {how}{use}");
                }
            }
        }

        if (handler.Spikes.Count > 0)
        {
            sb.AppendLine();
            sb.AppendLine($"Recent spikes over {handler.SpikeThresholdMs:F0} ms (newest first)");
            foreach (var sp in handler.Spikes.Take(10))
            {
                var top   = sp.Plugins.Count > 0 ? sp.Plugins[0] : default;
                var topMs = top.Name != null ? top.Draw + top.Upd : 0;
                var cause = sp.CapWaitMs > topMs && sp.CapWaitMs > sp.OtherMs ? $"FPS cap idle {sp.CapWaitMs:F1} ms"
                          : sp.OtherMs > topMs ? "game, GPU or Dalamud" : $"{top.Name} {topMs:F1} ms ({(top.Draw >= top.Upd ? "draw" : "update")})";
                sb.AppendLine($"  {sp.Time:HH:mm:ss}  {sp.FrameMs,6:F1} ms  plugins {sp.PluginsMs,5:F1}  other {sp.OtherMs,5:F1}  {cause}");
            }
        }

        // Injected DLLs and network connections stay out on purpose: they describe the person's PC
        // (installed software, IPs) and this is meant to be pasted somewhere public.
        sb.AppendLine("```");
        return sb.ToString();
    }

    // htop-ish bar: label, filled track, text drawn on top. `inner` draws a brighter segment (the game's share).
    // Text is left-anchored so changing digits only move its tail; `tag` sits pinned at the right end and
    // `tip` explains it on hover. Every bar is the same fixed height whatever it shows.
    private static void Meter(string label, double frac, string text, double inner = -1, string? tag = null, string? tip = null)
    {
        frac = Math.Clamp(frac, 0, 1);
        Ui.GoldText(label);
        ImGui.SameLine(MeterLabelW * ImGuiHelpers.GlobalScale);

        var dl    = ImGui.GetWindowDrawList();
        var start = ImGui.GetCursorScreenPos();
        var h     = ImGui.GetTextLineHeight() + 2;
        var w     = ImGui.GetContentRegionAvail().X;
        var end   = start + new Vector2(w, h);

        var fill = frac >= 0.85 ? Theme.ColRed : frac >= 0.6 ? Theme.ColGold : Theme.ColGreen;
        dl.AddRectFilled(start, end, ImGui.GetColorU32(Theme.ColWhite with { W = 0.06f }), 3f);
        dl.AddRectFilled(start, start + new Vector2((float)(w * frac), h), ImGui.GetColorU32(fill with { W = 0.35f }), 3f);
        if (inner >= 0)
            dl.AddRectFilled(start, start + new Vector2((float)(w * Math.Clamp(inner, 0, frac)), h), ImGui.GetColorU32(fill with { W = 0.7f }), 3f);

        // Clip so a long line on a narrow window cannot spill past the bar
        dl.PushClipRect(start, end, true);
        dl.AddText(new Vector2(start.X + 6, start.Y + 1), ImGui.GetColorU32(Theme.ColWhite), text);
        if (tag != null)
        {
            var ts = ImGui.CalcTextSize(tag);
            dl.AddText(new Vector2(end.X - ts.X - 6, start.Y + 1), ImGui.GetColorU32(Theme.ColWhite), tag);
        }
        dl.PopClipRect();

        ImGui.Dummy(new Vector2(w, h));
        if (tip != null && ImGui.IsItemHovered()) Ui.Tooltip(tip);
    }

    private const float MeterLabelW = 48f;

    // Same layout as a meter row, for text-only rows (Disk, Net) so they line up with the bars
    private static void InfoRow(string label, string text)
    {
        Ui.GoldText(label);
        ImGui.SameLine(MeterLabelW * ImGuiHelpers.GlobalScale);
        ImGui.SetCursorPosX(ImGui.GetCursorPosX() + 6);
        Ui.DimmedText(text);
    }
}
