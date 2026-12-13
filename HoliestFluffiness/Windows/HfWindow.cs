using System.Numerics;
using Dalamud.Bindings.ImGui;
using Dalamud.Interface.Utility.Raii;
using Dalamud.Interface.Windowing;

namespace HoliestFluffiness.Windows;

// Base for plugin windows. The styles pushed before the window begins and popped after it ends come from one
// UiScope, so PreDraw and PostDraw can never disagree on how much to pop.
public abstract class HfWindow(string name, ImGuiWindowFlags flags = ImGuiWindowFlags.None, bool forceMainWindow = false)
    : Window(name, flags, forceMainWindow)
{
    private UiScope frameStyle;

    // Colours and style vars that apply to the whole window, including its title bar and frame
    private protected virtual UiScope PushFrameStyle() => default;

    // Positioning, sizing or title changes that must happen before the window begins
    protected virtual void BeforeBegin() { }

    // Work that must run after the window's styles are popped
    protected virtual void AfterEnd() { }

    public sealed override void PreDraw()
    {
        BeforeBegin();
        frameStyle = PushFrameStyle();
    }

    public sealed override void PostDraw()
    {
        frameStyle.Dispose();
        frameStyle = default;
        AfterEnd();
    }
}

// A popup centred on the screen: popup theme, roomy padding, rounded frames
public abstract class HfPopupWindow(string name, ImGuiWindowFlags flags = ImGuiWindowFlags.None) : HfWindow(name, flags)
{
    // Appearing re-centres on every open; FirstUseEver centres once and then ImGui remembers where it was left
    protected virtual ImGuiCond CenterCondition => ImGuiCond.Appearing;

    protected override void BeforeBegin() =>
        ImGui.SetNextWindowPos(ImGui.GetMainViewport().GetCenter(), CenterCondition, new Vector2(0.5f, 0.5f));

    private protected override UiScope PushFrameStyle() => Styles.PopupTheme()
        .PushStyle(ImGuiStyleVar.WindowPadding, UiConst.PopupPadding)
        .PushStyle(ImGuiStyleVar.FrameRounding, UiConst.Rounding);
}

// A full window in the plugin theme, edge to edge: content draws its own padding
public abstract class HfThemedWindow(string name, ImGuiWindowFlags flags = ImGuiWindowFlags.None) : HfWindow(name, flags)
{
    private protected override UiScope PushFrameStyle() => Styles.WindowTheme()
        .PushStyle(ImGuiStyleVar.WindowPadding, Vector2.Zero)
        .PushStyle(ImGuiStyleVar.FrameRounding, UiConst.Rounding);
}

// A small chart window over a sample array the producer swaps on update: chart theme, stats cached per array
public abstract class HfChartWindow(string name)
    : HfWindow(name, ImGuiWindowFlags.NoScrollbar | ImGuiWindowFlags.NoScrollWithMouse)
{
    private float[]? statsFor;

    // Of the last array passed to UpdateStats; non-positive samples (timeouts, unfilled) are left out
    protected (int Samples, int Avg, int Min, int Max) Stats { get; private set; }

    private protected override UiScope PushFrameStyle() => Styles.ChartWindowTheme();

    protected void InitSize()
    {
        Size          = new Vector2(340, 180);
        SizeCondition = ImGuiCond.FirstUseEver;
    }

    // Recomputes Stats only when the producer swapped in a new array (reference equality)
    protected void UpdateStats(float[] data)
    {
        if (ReferenceEquals(statsFor, data)) return;
        statsFor = data;
        Stats    = SampleStats.Compute(data);
    }

    // The line plot filling the rest of the window
    protected static void Plot(string id, float[] data, float scaleMax)
    {
        using (ImRaii.PushColor(ImGuiCol.PlotLines, Theme.ColPlot))
            ImGui.PlotLines(id, data, data.Length, "", 0f, scaleMax, ImGui.GetContentRegionAvail());
    }
}
