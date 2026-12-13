using System.Numerics;
using Dalamud.Bindings.ImGui;
using Dalamud.Interface.Utility.Raii;
using HoliestFluffiness.Handlers;

namespace HoliestFluffiness.Windows;

public sealed class FpsChartWindow : HfWindow
{
    private readonly ServerInfoHandler handler;

    // ServerInfoHandler swaps the FpsChartData reference on new data, so reference equality
    // tells us whether these stats need recomputing.
    private float[]? cachedData;
    private int      cachedAvg, cachedMin, cachedMax;

    public FpsChartWindow(ServerInfoHandler handler) : base("FPS History##HFFpsChart")
    {
        this.handler  = handler;
        Size          = new Vector2(340, 180);
        SizeCondition = ImGuiCond.FirstUseEver;
        Flags         = ImGuiWindowFlags.NoScrollbar | ImGuiWindowFlags.NoScrollWithMouse;
    }


    private protected override UiScope PushFrameStyle() => Styles.ChartWindowTheme();

    public override void Draw()
    {
        var data = handler.FpsChartData;
        if (data.Length == 0)
        {
            Ui.DimmedText("Waiting for FPS data...");
            return;
        }

        if (!ReferenceEquals(cachedData, data))
        {
            cachedData = data;
            var (_, sAvg, sMin, sMax) = SampleStats.Compute(data);
            cachedAvg = sAvg;
            cachedMin = sMin;
            cachedMax = sMax;
        }

        Ui.GoldText($"avg {cachedAvg} fps");

        var rangeText = $"min {cachedMin}  max {cachedMax}";
        Ui.SameLineRight(rangeText);
        Ui.DimmedText(rangeText);

        var plotSize = ImGui.GetContentRegionAvail();
        var scaleMax = cachedMax > 0 ? cachedMax * 1.15f : 60f;

        using (ImRaii.PushColor(ImGuiCol.PlotLines, Theme.ColPlot))
        {
            ImGui.PlotLines("##fps", data, data.Length, "", 0f, scaleMax, plotSize);
        }
    }
}
