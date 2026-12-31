using System;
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

// A small add/edit form. A normal window rather than a modal, so the game stays playable while it's open.
public abstract class HfFormWindow : HfPopupWindow
{
    private readonly string id;
    private string? error;

    protected HfFormWindow(string id, float contentWidth)
        : base($"Edit###{id}", ImGuiWindowFlags.AlwaysAutoResize | ImGuiWindowFlags.NoScrollbar | ImGuiWindowFlags.NoCollapse)
    {
        this.id      = id;
        ContentWidth = contentWidth;
    }

    protected float ContentWidth { get; }

    public event Action? Saved;

    protected abstract bool IsNew { get; }

    // Returns true when a field was submitted with Enter
    protected abstract bool DrawFields();

    // Returns what's wrong with the input, or null once saved
    protected abstract string? Save();

    protected override ImGuiCond CenterCondition => ImGuiCond.FirstUseEver;

    // Window theme instead of the popup one, for the input colours
    private protected override UiScope PushFrameStyle() => Styles.WindowTheme()
        .PushStyle(ImGuiStyleVar.WindowPadding, UiConst.PopupPadding)
        .PushStyle(ImGuiStyleVar.FrameRounding, UiConst.Rounding);

    // Doesn't focus a field: that would eat the movement keys
    protected void OpenForm(string title)
    {
        WindowName = $"{title}###{id}";
        error      = null;
        IsOpen     = true;
        BringToFront();
    }

    public sealed override void Draw()
    {
        ImGui.PushTextWrapPos(ImGui.GetCursorPosX() + ContentWidth);
        var submit = DrawFields();
        if (error != null)
        {
            using (ImRaii.PushColor(ImGuiCol.Text, Theme.ColRed))
                ImGui.TextUnformatted(error);
        }
        ImGui.PopTextWrapPos();

        ImGui.Dummy(new Vector2(ContentWidth, 4));
        var size = new Vector2((ContentWidth - ImGui.GetStyle().ItemSpacing.X) / 2f, 0);
        using (Styles.GreenButton())
            submit |= ImGui.Button(IsNew ? "Add##formsave" : "Save##formsave", size);
        ImGui.SameLine();
        using (Styles.GreyButton())
        {
            if (ImGui.Button("Cancel##formcancel", size)) IsOpen = false;
        }

        if (!submit) return;
        error = Save();
        if (error != null) return;
        IsOpen = false;
        Saved?.Invoke();
    }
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
