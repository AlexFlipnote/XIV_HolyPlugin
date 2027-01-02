using System.Numerics;
using Dalamud.Bindings.ImGui;
using HoliestFluffiness.Handlers;

namespace HoliestFluffiness.Windows;

// What the progress view shows. Made up when it comes from /hdebug
internal sealed record SweepProgress(string District, int Ward, bool Subdivision, string Status, int Found, int Done);

// Progress popup for ApartmentSweepHandler while it runs (with Cancel), then the outcome with an
// OK button once it finishes. Only ever appears as the direct result of pressing "Find apartment".
public sealed class ApartmentSweepWindow : HfPopupWindow
{
    private const float ContentWidth = 280f;

    private readonly ApartmentSweepHandler handler;

    public ApartmentSweepWindow(ApartmentSweepHandler handler)
        : base("Apartment Sweep##HFApartmentSweep",
               ImGuiWindowFlags.AlwaysAutoResize | ImGuiWindowFlags.NoScrollbar |
               ImGuiWindowFlags.NoSavedSettings  | ImGuiWindowFlags.NoCollapse)
    {
        this.handler       = handler;
        ShowCloseButton    = false;
        RespectCloseHotkey = false;
    }

    private SweepProgress?        previewProgress;
    private ApartmentSweepResult? previewResult;
    private bool                  previewCanContinue;

    internal bool IsPreviewing(SweepProgress? progress, ApartmentSweepResult? result) =>
        previewProgress == progress && previewResult == result;

    internal void Preview(SweepProgress? progress, ApartmentSweepResult? result, bool canContinue = false)
    {
        previewProgress    = progress;
        previewResult      = result;
        previewCanContinue = canContinue;
    }

    internal void EndPreview() => Preview(null, null);

    public override void PreOpenCheck()
    {
        var real = handler.IsRunning || handler.Result != null;
        if (real) EndPreview();
        IsOpen = real || previewProgress != null || previewResult != null;
    }

    protected override void DrawContent()
    {
        if (handler.IsRunning)
            DrawProgress(new SweepProgress(handler.District, handler.CurrentWard, handler.CurrentIsSubdivision, handler.Status, handler.FoundCount, handler.BuildingIndex));
        else if (handler.Result is { } result) DrawResult(result, handler.CanContinue);
        else if (previewProgress != null) DrawProgress(previewProgress);
        else if (previewResult != null) DrawResult(previewResult, previewCanContinue);
    }

    private void DrawProgress(SweepProgress p)
    {
        Ui.Title("Looking for an apartment");

        var division = p.Subdivision ? "subdivision" : "main";
        ImGui.TextUnformatted($"{p.District}, ward {p.Ward}, {division}");
        Ui.DimmedText(p.Status);
        if (p.Found > 0)
            Ui.DimmedText($"Found so far: {p.Found}");
        ImGui.Dummy(new Vector2(0, 4));

        Widgets.Bar((float)p.Done / ApartmentSweepHandler.BuildingCount, new Vector2(ContentWidth, ImGui.GetFrameHeight()),
            $"{p.Done}/{ApartmentSweepHandler.BuildingCount}");
        ImGui.Dummy(new Vector2(0, 4));

        if (Widgets.CenteredButton("Cancel", Styles.GreyButton()))
        {
            EndPreview();
            handler.Cancel();
        }
    }

    private void DrawResult(ApartmentSweepResult result, bool canContinue)
    {
        switch (result.Outcome)
        {
            case ApartmentSweepOutcome.Found:
                var latest = result.Found[^1];
                Ui.Title("Vacant apartment found!");
                ImGui.TextUnformatted($"{result.District}, {Describe(latest)}");
                Ui.DimmedText(latest.Vacant > 1
                    ? $"{latest.Vacant} rooms free, the first is room {latest.Room}."
                    : $"Room {latest.Room} is free.");
                Ui.DimmedText($"Checked {result.Checked} of {ApartmentSweepHandler.BuildingCount} buildings.");
                if (result.Found.Count > 1)
                    DrawFoundList(result, "Found this run:");
                break;

            case ApartmentSweepOutcome.Exhausted:
                Ui.Title(result.Found.Count == 0 ? "No vacant apartments" : "Apartment sweep finished");
                if (result.Found.Count == 0)
                    Ui.DimmedText($"Every building in {result.District} is full.");
                else
                    DrawFoundList(result, $"Buildings with vacancies in {result.District}:");
                break;

            default:
                Ui.Title("Apartment sweep stopped");
                ImGui.PushTextWrapPos(ImGui.GetCursorPosX() + ContentWidth);
                Ui.DimmedTextWrapped(result.Error ?? "Unknown error.");
                ImGui.PopTextWrapPos();
                if (result.Found.Count > 0)
                    DrawFoundList(result, "Found before stopping:");
                break;
        }

        ImGui.Dummy(new Vector2(ContentWidth, 4));

        const float btnW = UiConst.DialogButtonWidth;
        var rowWidth = canContinue ? btnW * 2 + ImGui.GetStyle().ItemSpacing.X : btnW;
        Ui.CenterCursorForWidth(rowWidth);

        if (canContinue)
        {
            using (Styles.GreyButton())
            {
                if (ImGui.Button("Continue", new Vector2(btnW, 0)))
                {
                    // Would start walking for real
                    if (previewResult != null) EndPreview();
                    else handler.Continue();
                }
            }
            if (ImGui.IsItemHovered())
                Ui.Tooltip("Keep searching from the next building and collect more vacancies.");
            ImGui.SameLine();
        }

        using (Styles.PrimaryButton())
        {
            if (ImGui.Button("OK", new Vector2(btnW, 0)))
            {
                EndPreview();
                handler.ClearResult();
            }
        }
    }

    private static void DrawFoundList(ApartmentSweepResult result, string heading)
    {
        ImGui.Dummy(new Vector2(0, 4));
        ImGui.TextUnformatted(heading);
        foreach (var v in result.Found)
            Ui.DimmedText($"- {Describe(v)}: {v.Vacant} free (first: room {v.Room})");
    }

    private static string Describe(ApartmentVacancy v) => $"Ward {v.Ward} ({(v.Subdivision ? "subdivision" : "main")})";
}
