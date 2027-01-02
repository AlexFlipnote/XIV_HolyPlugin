using System;
using System.Collections.Generic;
using System.Numerics;
using Dalamud.Bindings.ImGui;
using Dalamud.Plugin;
using Dalamud.Plugin.Services;
using HoliestFluffiness.Handlers;

namespace HoliestFluffiness.Windows;

// /hdebug: what is eating the frame, the CPU and the memory. Sampling only runs while this window is open.
public sealed partial class ProcessMonitorWindow : HfWindow
{
    private readonly Configuration         config;
    private readonly ProcessMonitorHandler handler;
    private readonly ISigScanner           sigScanner;
    private readonly IDalamudPluginInterface pluginInterface;

    private static readonly string[] TabNames = ["Plugins", "Sources", "Spikes", "Threads", "Injected", "I/O", "Memory", "Debug"];
    private readonly string[] tabNames;
    private int tab;

    private string pluginSearch = "";
    private string sourceSearch = "";
    private bool   hideIdlePlugins;
    private bool   hideSelf;
    private bool   hideIdleThreads;

    // Snapshot of the plugin rows while frozen. The handler swaps in a new list on every refresh,
    // so holding the old reference is enough to stop the table moving.
    private List<PluginStatRow>? frozenPlugins;

    private const int PCName = 0, PCFrame = 1, PCTotal = 2, PCDraw = 3, PCUpdate = 4, PCPeak = 5, PCHooks = 6, PCTex = 7, PCTrend = 8, PCGpu = 9;
    private const int TCTid = 0, TCName = 1, TCStart = 2, TCCpu = 3, TCTime = 4;

    private readonly List<PluginStatRow> pluginBuf = [];
    private readonly List<ThreadStatRow> threadBuf = [];

    internal ProcessMonitorWindow(Configuration config, ProcessMonitorHandler handler, ISigScanner sigScanner,
        IDalamudPluginInterface pluginInterface) : base("hdebug##HFProcessMonitor")
    {
        this.config     = config;
        this.handler    = handler;
        this.sigScanner = sigScanner;
        this.pluginInterface = pluginInterface;
        tabNames = pluginInterface.IsDev ? [.. TabNames, "UI"] : TabNames;
        hideIdlePlugins          = config.HdebugHideIdlePlugins;
        hideSelf                 = config.HdebugHideSelf;
        hideIdleThreads          = config.HdebugHideIdleThreads;
        handler.SpikeThresholdMs = Math.Clamp(config.HdebugSpikeThresholdMs, 10f, 200f);
        handler.IgnoreLoading    = config.HdebugIgnoreLoading;
        Size          = new Vector2(720, 520);
        SizeCondition = ImGuiCond.FirstUseEver;
    }

    private protected override UiScope PushFrameStyle() => Styles.WindowTheme()
        .PushStyle(ImGuiStyleVar.CellPadding,   UiConst.CellPadding);

    public override void OnOpen()  => handler.Start();
    public override void OnClose()
    {
        handler.Stop();
        frozenPlugins = null;
        CloseSamples();
    }

    // Scrolling tables fill the space left, but never shrink below a header plus 5 rows; on a short
    // window the window itself scrolls to reach them instead of the table collapsing to nothing.
    private const int MinTableRows = 5;
    private static Vector2 ScrollTableSize()
    {
        var rowH = ImGui.GetTextLineHeight() + ImGui.GetStyle().CellPadding.Y * 2;
        var minH = rowH * (MinTableRows + 1) + ImGui.GetStyle().ScrollbarSize * 0.5f;
        return new Vector2(0, Math.Max(ImGui.GetContentRegionAvail().Y, minH));
    }

    protected override void DrawContent()
    {
        // Plugin stats refresh from the handler's own draw hook, so they keep up even while collapsed
        DrawMeters();
        ImGui.Spacing();

        tab = Widgets.Segmented("hdbgtabs", tabNames, tab);
        ImGui.Spacing();

        switch (tabNames[tab])
        {
            case "Plugins":  DrawPlugins();  break;
            case "Sources":  DrawSources();  break;
            case "Spikes":   DrawSpikes();   break;
            case "Threads":  DrawThreads();  break;
            case "Injected": DrawInjected(); break;
            case "I/O":      DrawIo();       break;
            case "Memory":   DrawMemory();   break;
            case "Debug":    DrawDebug();    break;
            case "UI":       DrawGallery();  break;
        }
    }
}
