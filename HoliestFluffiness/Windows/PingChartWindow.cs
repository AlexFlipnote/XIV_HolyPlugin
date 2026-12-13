using System.Net;
using Dalamud.Bindings.ImGui;
using HoliestFluffiness.Handlers;

namespace HoliestFluffiness.Windows;

public sealed class PingChartWindow : HfChartWindow
{
    private readonly ServerInfoHandler handler;

    public PingChartWindow(ServerInfoHandler handler) : base("Ping History##HFPingChart")
    {
        this.handler = handler;
        InitSize();
    }

    public override void Draw()
    {
        var data = handler.PingChartData;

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

        UpdateStats(data);
        var (samples, avg, min, max) = Stats;
        var timeouts = data.Length - samples;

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

        Plot("##ping", data, max > 0 ? max * 1.3f : 200f);
    }
}
