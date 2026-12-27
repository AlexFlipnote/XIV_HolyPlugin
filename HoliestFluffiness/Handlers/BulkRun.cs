using System;
using System.Collections.Generic;

namespace HoliestFluffiness.Handlers;

// A long job that works through a list one item at a time: pausing, retry/skip, the time estimate and the
// summary. The settings window draws any of these with DrawBulkRun, so a new one only brings its own steps.
public abstract class BulkRun
{
    // Weighted toward recent items so a slowdown (login queues, congestion) shows up quickly
    private const double RecentWeight = 0.3;
    private DateTime itemStartedAt;
    private TimeSpan? averageItem;
    // Index of the last item that paused on a problem, -1 for none
    private int troubledItem = -1;

    public abstract bool IsRunning { get; }
    public abstract bool IsPaused { get; }
    // Pause asked for: it takes effect once the current item is done
    public bool PauseRequested { get; private set; }
    // Why the run paused, null when paused by hand
    public string? PauseReason { get; private set; }
    // Paused on a problem with the current item: Retry and Skip make sense
    public bool PausedOnError { get; private set; }
    public string Status { get; protected set; } = "";

    // Also the index of the item being worked on; everything before it is done
    public int Done { get; protected set; }
    public abstract int Total { get; }

    // What one item is called in the button tooltips, like "bid"
    public abstract string ItemName { get; }
    // Headline for the current state, paused or not
    public abstract string Title { get; }
    public abstract string? CurrentLabel { get; }
    // The counts under the progress bar
    public abstract string Stats { get; }
    // Set when the run ends, until the player clicks it away
    public BulkRunSummary? Summary { get; protected set; }

    // Average time for every item left, less what the current one has already taken, once one has been
    // timed. Never below the items after the current one, so a slow item doesn't run the count down to zero.
    public TimeSpan? Remaining
    {
        get
        {
            if (averageItem is not { } avg) return null;
            var left = Total - Done;
            if (left <= 0) return TimeSpan.Zero;

            var estimate = avg * left;
            if (!IsPaused) estimate -= DateTime.UtcNow - itemStartedAt;
            var floor = avg * (left - 1);
            return estimate > floor ? estimate : floor;
        }
    }

    // Finishes the item in progress first; stopping halfway through one would be half a step
    public void RequestPause()
    {
        if (!IsRunning || IsPaused) return;
        PauseRequested = true;
    }

    // Retries the current item after a problem, or goes on with the next one
    public void Resume()
    {
        if (!IsPaused) return;
        ClearPause();
        Next();
    }

    public void Skip()
    {
        if (!IsPaused || Done >= Total) return;
        OnSkipped();
        Done++;
        Resume();
    }

    public abstract void Stop();

    public void ClearSummary() => Summary = null;

    // Starts the item at Done, or ends the run when there is none
    protected abstract void Next();

    // The player skipped the current item; Done still points at it
    protected abstract void OnSkipped();

    protected void ResetProgress()
    {
        Done         = 0;
        averageItem  = null;
        troubledItem = -1;
        Summary      = null;
        ClearPause();
    }

    protected void MarkPaused(string? reason, bool error)
    {
        PauseRequested = false;
        PauseReason    = reason;
        PausedOnError  = error;
        if (error) troubledItem = Done;
        Status         = "Paused";
    }

    protected void ItemStarted() => itemStartedAt = DateTime.UtcNow;

    // A retry restarts the clock halfway through the item, so a 90s bid counted as 34s and wrecked the estimate
    protected void ItemFinished()
    {
        if (troubledItem != Done)
        {
            var took    = DateTime.UtcNow - itemStartedAt;
            averageItem = averageItem is { } avg ? avg * (1 - RecentWeight) + took * RecentWeight : took;
        }
        Done++;
    }

    private void ClearPause()
    {
        PauseRequested = false;
        PauseReason    = null;
        PausedOnError  = false;
    }
}

public sealed record BulkRunSummary(string Title, string Line, IReadOnlyList<BulkRunList> Lists,
    string? Note = null, BulkRunCopy? Copy = null);

// A list in the summary, left out when empty. Highlight is for good news.
public sealed record BulkRunList(string Heading, IReadOnlyList<string> Items, bool Highlight = false);

// An extra summary button that puts Text on the clipboard
public sealed record BulkRunCopy(string Label, string Tooltip, string Text);
