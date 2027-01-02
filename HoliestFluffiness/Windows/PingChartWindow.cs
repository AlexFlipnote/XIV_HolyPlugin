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

    protected override void DrawContent()
    {
        var data = handler.PingChartData;

        var address   = handler.ConnectedAddress;
        var connected = !IPAddress.IsLoopback(address);

        if (data.Length == 0)
        {
            DrawServer(address, connected);
            Ui.DimmedText("Waiting for ping data...");
            return;
        }

        UpdateStats(data);
        var (samples, avg, min, max) = Stats;
        var timeouts = data.Length - samples;

        Ui.Title($"{avg} ms");
        var rangeText = $"min {min}  max {max}";
        Ui.SameLineRight(rangeText);
        Ui.DimmedText(rangeText);

        DrawServer(address, connected);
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

        Plot(data, max > 0 ? max * 1.3f : 200f, "ms", markGaps: true);
    }

    private static void DrawServer(IPAddress address, bool connected)
    {
        if (connected) Ui.DimmedText($"Server {address}");
        else Ui.RedText("Not connected");
    }
}
