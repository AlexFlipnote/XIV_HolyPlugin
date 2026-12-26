using System;
using System.Numerics;
using Dalamud.Bindings.ImGui;
using Dalamud.Interface.Utility.Raii;
using HoliestFluffiness.Handlers;

namespace HoliestFluffiness.Windows;

// The progress view shared by every BulkRun, drawn in place of whatever started it
public partial class ConfigWindow
{
    // Why a new run can't start now: they all switch characters, so only one at a time
    private string? BulkRunBusyReason() =>
        lotteryRun.IsRunning      ? "House bids is busy with a run, wait for it or stop it first." :
        characterUpdate.IsRunning ? "The Database updater is running, wait for it or stop it first." :
        switchBusyReason();

    // False when there is nothing to show, so the caller draws its normal controls
    private static bool DrawBulkRun(BulkRun run)
    {
        if (run.IsRunning) DrawBulkRunProgress(run);
        else if (run.Summary is { } summary) DrawBulkRunSummary(run, summary);
        else return false;
        return true;
    }

    private static void DrawBulkRunSummary(BulkRun run, BulkRunSummary summary)
    {
        ImGui.Dummy(new Vector2(0, 12));
        CenteredText(summary.Title, Theme.ColGold);
        CenteredText(summary.Line, null);

        foreach (var list in summary.Lists)
        {
            if (list.Items.Count == 0) continue;
            ImGui.Dummy(new Vector2(0, 2));
            CenteredText(list.Heading, list.Highlight ? Theme.ColGold : null);
            foreach (var item in list.Items) CenteredText(item, list.Highlight ? null : Theme.ColWhiteDim);
        }
        if (summary.Note != null)
        {
            ImGui.Dummy(new Vector2(0, 2));
            CenteredText(summary.Note, Theme.ColWhiteDim);
        }

        ImGui.Dummy(new Vector2(0, 6));
        var btnW  = UiConst.DialogButtonWidth;
        var style = ImGui.GetStyle();
        var copyW = summary.Copy != null ? ImGui.CalcTextSize(summary.Copy.Label).X + style.FramePadding.X * 2 + style.ItemSpacing.X : 0;
        Ui.CenterCursorForWidth(btnW + copyW);
        if (summary.Copy is { } copy)
        {
            using (Styles.GoldButton())
            {
                if (ImGui.Button($"{copy.Label}##bulkruncopy")) ImGui.SetClipboardText(copy.Text);
            }
            if (ImGui.IsItemHovered()) Ui.Tooltip(copy.Tooltip);
            ImGui.SameLine();
        }
        using (StopButtonStyle())
        {
            if (ImGui.Button("OK##bulkrunok", new Vector2(btnW, 0))) run.ClearSummary();
        }
    }

    private static void DrawBulkRunProgress(BulkRun run)
    {
        const float barWidth = 320f;
        var btnW    = UiConst.DialogButtonWidth;
        var btnSize = new Vector2(btnW, 0);
        var spacing = ImGui.GetStyle().ItemSpacing.X;

        ImGui.Dummy(new Vector2(0, 12));
        CenteredText(run.Title, Theme.ColGold);
        if (run.CurrentLabel is { } label)
            CenteredText($"{(run.IsPaused && !run.PausedOnError ? "Next: " : "")}{label}", null);

        var status = run.IsPaused ? run.PauseReason : run.PauseRequested ? $"Pausing after this {run.ItemName}..." : run.Status;
        if (!string.IsNullOrEmpty(status))
        {
            if (ImGui.CalcTextSize(status).X <= barWidth)
            {
                CenteredText(status, Theme.ColWhiteDim);
            }
            else
            {
                Ui.CenterCursorForWidth(barWidth);
                ImGui.PushTextWrapPos(ImGui.GetCursorPosX() + barWidth);
                Ui.DimmedTextWrapped(status);
                ImGui.PopTextWrapPos();
            }
        }

        ImGui.Dummy(new Vector2(0, 4));
        Ui.CenterCursorForWidth(barWidth);
        DrawGoldBar(run.Total == 0 ? 0 : (float)run.Done / run.Total, barWidth, $"{run.Done}/{run.Total}");
        var stats = run.Stats;
        if (run.Remaining is { } left && run.Done < run.Total) stats += $", about {FormatDuration(left)} left";
        CenteredText(stats, Theme.ColWhiteDim);
        ImGui.Dummy(new Vector2(0, 6));

        var buttons = run.IsPaused && run.PausedOnError ? 3 : 2;
        Ui.CenterCursorForWidth(btnW * buttons + spacing * (buttons - 1));
        if (!run.IsPaused)
        {
            using (Styles.GoldButton())
            using (ImRaii.Disabled(run.PauseRequested))
            {
                if (ImGui.Button("Pause##bulkrun", btnSize)) run.RequestPause();
            }
            if (ImGui.IsItemHovered(ImGuiHoveredFlags.AllowWhenDisabled)) Ui.Tooltip($"Pauses once the current {run.ItemName} is done.");
        }
        else
        {
            // Read once: Resume clears it halfway through this block
            var onError = run.PausedOnError;
            using (Styles.GreenButton())
            {
                if (ImGui.Button(onError ? "Retry##bulkrun" : "Resume##bulkrun", btnSize)) run.Resume();
            }
            if (onError)
            {
                ImGui.SameLine();
                using (StopButtonStyle())
                {
                    if (ImGui.Button("Skip##bulkrun", btnSize)) run.Skip();
                }
                if (ImGui.IsItemHovered()) Ui.Tooltip($"Leave this {run.ItemName} and go on with the next one.");
            }
        }
        ImGui.SameLine();
        using (StopButtonStyle())
        {
            if (ImGui.Button("Stop##bulkrun", btnSize)) run.Stop();
        }
    }

    // Same look as the media player's bar: gold fill, the label outlined so it reads over both halves
    private static void DrawGoldBar(float fraction, float width, string label)
    {
        var pos  = ImGui.GetCursorScreenPos();
        var size = new Vector2(width, ImGui.GetFrameHeight());
        using (ImRaii.PushColor(ImGuiCol.PlotHistogram, Theme.ColGold, Theme.UseCustom)
                     .Push(ImGuiCol.FrameBg, Theme.ColGoldSub, Theme.UseCustom))
            ImGui.ProgressBar(fraction, size, "");

        var labelSize = ImGui.CalcTextSize(label);
        OverlayDraw.DrawTextShadowed(ImGui.GetWindowDrawList(), label, pos + (size - labelSize) / 2f, 2);
    }

    private static void CenteredText(string text, Vector4? color)
    {
        Ui.CenterCursorForWidth(ImGui.CalcTextSize(text).X);
        if (color is { } col) Ui.ColoredText(col, text);
        else ImGui.TextUnformatted(text);
    }

    // The theme's grey steps one notch lighter than Styles.GreyButton: plain grey vanishes on this window's background
    private static UiScope StopButtonStyle() => new(
        ImRaii.PushColor(ImGuiCol.Button, Theme.ColGreyHov)
            .Push(ImGuiCol.ButtonHovered, Theme.ColGreyAct)
            .Push(ImGuiCol.ButtonActive, Theme.ColGreyAct)
            .Push(ImGuiCol.Text, Theme.ColWhite));

    private static string FormatDuration(TimeSpan t) =>
        t.TotalMinutes >= 60 ? $"{(int)t.TotalHours}h {t.Minutes}m" :
        t.TotalMinutes >= 1  ? $"{(int)Math.Ceiling(t.TotalMinutes)} min" :
                               "less than a minute";
}
