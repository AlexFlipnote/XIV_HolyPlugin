using System.Numerics;
using Dalamud.Bindings.ImGui;
using HoliestFluffiness.Handlers;

namespace HoliestFluffiness.Windows;

// A bulk run that does nothing at all, so the progress and summary views can be looked at from /hdebug
internal sealed class PreviewBulkRun : BulkRun
{
    private bool running;
    private bool paused;

    public bool IsShown => running || Summary != null;

    public override bool IsRunning => running;
    public override bool IsPaused  => paused;
    public override int  Total     => 8;
    public override string ItemName => "bid";
    public override string Title => paused ? "House bids paused" : "Placing house bids";
    public override string? CurrentLabel => "Fluffy Example @ Phantom";
    public override string Stats => $"{Done} placed, 0 failed";

    public void ShowProgress()
    {
        ResetProgress();
        running = true;
        paused  = false;
        Done    = 3;
        Status  = "Walking to the placard...";
    }

    public void ShowProblem()
    {
        ShowProgress();
        paused = true;
        MarkPaused("The placard never opened, somebody may have been standing on it.", error: true);
    }

    public void ShowSummary()
    {
        running = false;
        Summary = new BulkRunSummary("House bids finished", "6 placed, 2 failed",
        [
            new("Placed", ["Fluffy Example: Mist W17 P45", "Holy Sample: Goblet W3 P12"], Highlight: true),
            new("Failed", ["Test Person: the placard never opened"]),
        ], "Made up for the preview, nobody bid on anything.", new("Copy failed", "Copies the failed ones", "Just a preview"));
    }

    // Nothing ever finishes in here, so a pause doesn't wait for it
    public void PauseIfAsked()
    {
        if (!PauseRequested) return;
        paused = true;
        MarkPaused(null, error: false);
    }

    public void Close()
    {
        running = false;
        Summary = null;
    }

    public override void Stop() => ShowSummary();
    protected override void OnSkipped() { }
    protected override void Next() => paused = false;
}

internal sealed class BulkRunPreviewWindow : HfPopupWindow
{
    private const float ContentWidth = 420f;

    private readonly PreviewBulkRun run;

    public BulkRunPreviewWindow(PreviewBulkRun run)
        : base("Bulk run##HFBulkRunPreview", ImGuiWindowFlags.AlwaysAutoResize | ImGuiWindowFlags.NoSavedSettings | ImGuiWindowFlags.NoCollapse)
    {
        this.run           = run;
        ShowCloseButton    = false;
        RespectCloseHotkey = false;
    }

    public override void PreOpenCheck() => IsOpen = run.IsShown;

    protected override void DrawContent()
    {
        ImGui.Dummy(new Vector2(ContentWidth, 0));
        ConfigWindow.DrawBulkRun(run);
        run.PauseIfAsked();
    }
}
