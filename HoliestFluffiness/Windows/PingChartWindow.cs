using System.Net;
using System.Numerics;
using Dalamud.Bindings.ImGui;
using Dalamud.Interface.Windowing;
using HoliestFluffiness.Handlers;

namespace HoliestFluffiness.Windows;

public sealed class PingChartWindow : Window
{
    private readonly ServerInfoHandler handler;

    // ServerInfoHandler swaps the PingChartData reference on new data, so reference equality
    // tells us whether these stats need recomputing.
    private float[]? cachedData;
    private int      cachedTimeouts;
    private int      cachedAvg, cachedMin, cachedMax;

    public PingChartWindow(ServerInfoHandler handler) : base("Ping History##HFPingChart")
    {
        this.handler  = handler;
        Size          = new Vector2(340, 180);
        SizeCondition = ImGuiCond.FirstUseEver;
        Flags         = ImGuiWindowFlags.NoScrollbar | ImGuiWindowFlags.NoScrollWithMouse;
    }


    public override void PreDraw() => Styles.PushChartWindowTheme();

    public override void PostDraw() => Styles.PopChartWindowTheme();

    public override void Draw()
    {
        var data = handler.PingChartData;
        if (data.Length > 0 && !ReferenceEquals(cachedData, data))
        {
            cachedData = data;
            var (samples, sAvg, sMin, sMax) = SampleStats.Compute(data);
            cachedTimeouts = data.Length - samples;
            cachedAvg      = sAvg;
            cachedMin      = sMin;
            cachedMax      = sMax;
        }

        var address = handler.ConnectedAddress;
        if (IPAddress.IsLoopback(address))
            Ui.RedText("Not connected");
        else
            Ui.GoldText($"Server: {address}");

        if (data.Length == 0)
        {
            Ui.DimmedText("Waiting for ping data...");
            return;
        }

        var avg      = cachedAvg;
        var min      = cachedMin;
        var max      = cachedMax;
        var timeouts = cachedTimeouts;

        var timeoutText = $"{timeouts} TimeOut";
        Ui.SameLineRight(timeoutText);
        if (timeouts > 0)
        {
            // Red count, T and O spell out what the server bar's "TO" stands for
            Ui.RedText($"{timeouts} T");
            ImGui.SameLine(0, 0); Ui.DimmedText("ime");
            ImGui.SameLine(0, 0); Ui.RedText("O");
            ImGui.SameLine(0, 0); Ui.DimmedText("ut");
        }
        else
            Ui.DimmedText(timeoutText);

        Ui.GoldText($"avg {avg}ms");

        var rangeText = $"min {min}ms  max {max}ms";
        Ui.SameLineRight(rangeText);
        Ui.DimmedText(rangeText);

        var plotSize = ImGui.GetContentRegionAvail();
        var scaleMax = max > 0 ? max * 1.3f : 200f;

        ImGui.PushStyleColor(ImGuiCol.PlotLines, Theme.ColPlot);
        ImGui.PlotLines("##ping", data, data.Length, "", 0f, scaleMax, plotSize);
        ImGui.PopStyleColor(1);
    }
}
