using HoliestFluffiness.Handlers;

namespace HoliestFluffiness.Windows;

public sealed class FpsChartWindow : HfChartWindow
{
    private readonly ServerInfoHandler handler;

    public FpsChartWindow(ServerInfoHandler handler) : base("FPS History##HFFpsChart")
    {
        this.handler = handler;
        InitSize();
    }

    protected override void DrawContent()
    {
        var data = handler.FpsChartData;
        if (data.Length == 0)
        {
            Ui.DimmedText("Waiting for FPS data...");
            return;
        }

        UpdateStats(data);
        var (_, avg, min, max) = Stats;

        Ui.Title($"{avg} fps");
        var rangeText = $"min {min}  max {max}";
        Ui.SameLineRight(rangeText);
        Ui.DimmedText(rangeText);

        Plot(data, max > 0 ? max * 1.15f : 60f, "fps");
    }
}
