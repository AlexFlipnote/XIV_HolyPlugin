using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Dalamud.Plugin.Services;

namespace HoliestFluffiness.Handlers;

// The Database updater: logs into one character after another so the login sequence refreshes their info.
// A character that doesn't answer in time is skipped and listed in the summary, so one bad login can't hold
// up a run left alone for the night; only a problem with Lifestream itself pauses it.
public sealed class CharacterUpdateHandler : BulkRun, IDisposable
{
    private enum Stage { Idle, Saving, Login, Info, FcPoints, Paused }

    private static readonly TimeSpan LoginTimeout    = TimeSpan.FromSeconds(60);
    private static readonly TimeSpan InfoTimeout     = TimeSpan.FromSeconds(30);
    private static readonly TimeSpan FcPointsTimeout = TimeSpan.FromSeconds(20);

    private readonly CharacterSwitcher switcher;
    private readonly LoginInfoHandler  loginInfoHandler;
    private readonly IFramework        framework;
    private readonly IClientState      clientState;
    private readonly IObjectTable      objectTable;
    private readonly IChatGui          chatGui;
    private readonly IPluginLog        log;

    private Stage stage = Stage.Idle;
    private DateTime stageStartedAt;
    private List<CharacterRecord> characters = [];
    private CharacterRecord? Current => Done < characters.Count ? characters[Done] : null;
    private readonly List<string> skipped = [];
    private int updated;
    private Task<bool>? saveTask;

    // Set by events, some from pool threads; read on the framework thread
    private volatile bool loginSeen;
    private volatile bool infoReady;
    private volatile bool fcPointsReady;

    public override bool IsRunning => stage != Stage.Idle;
    public override bool IsPaused  => stage == Stage.Paused;
    public override int Total      => characters.Count;

    public override string ItemName => "character";
    public override string Title =>
        !IsPaused     ? "Updating characters" :
        PausedOnError ? "Paused: this character needs a look" : "Paused";
    public override string? CurrentLabel => Current is { } c ? Label(c) : null;
    public override string Stats => $"Updated: {updated}" + (skipped.Count > 0 ? $", skipped: {skipped.Count}" : "");

    public CharacterUpdateHandler(CharacterSwitcher switcher, LoginInfoHandler loginInfoHandler, IFramework framework,
        IClientState clientState, IObjectTable objectTable, IChatGui chatGui, IPluginLog log)
    {
        this.switcher         = switcher;
        this.loginInfoHandler = loginInfoHandler;
        this.framework        = framework;
        this.clientState      = clientState;
        this.objectTable      = objectTable;
        this.chatGui          = chatGui;
        this.log              = log;
    }

    private static string Label(CharacterRecord c) => $"{c.Name} @ {c.World}";

    public void Start(IReadOnlyList<CharacterRecord> list)
    {
        if (IsRunning || list.Count == 0) return;

        // The logged in character goes first, it only needs a save. OrderBy keeps the rest in place.
        var currentKey = Player.CurrentKey(objectTable);
        characters = [.. list.OrderBy(c => c.Key == currentKey ? 0 : 1)];
        updated    = 0;
        skipped.Clear();
        ResetProgress();
        Subscribe();
        log.Info("CharacterUpdate: starting with {Count} character(s).", Total);
        Next();
    }

    public override void Stop() => End(finished: false);

    private void End(bool finished)
    {
        if (stage == Stage.Idle) return;
        Unsubscribe();
        stage = Stage.Idle;

        Summary = new BulkRunSummary(
            finished ? "Character update done" : "Character update stopped",
            $"Updated {updated} of {Total} character(s).",
            [new BulkRunList("Skipped:", [.. skipped])]);

        var line = $"{updated}/{Total} character(s) updated" + (skipped.Count > 0 ? $", {skipped.Count} skipped" : "");
        log.Info("CharacterUpdate: {State}: {Line}", finished ? "done" : "stopped", line);
        chatGui.Print($"[HF] Character update {(finished ? "done" : "stopped")}: {line}.");
        if (finished) Toasts.Show("Character update", line + ".");
    }

    private void Pause(string? reason, bool error)
    {
        MarkPaused(reason, error);
        EnterStage(Stage.Paused);
        log.Info("CharacterUpdate: paused: {Reason}", reason ?? "by hand");
        if (error) chatGui.PrintError($"[HF] Character update paused: {reason}.");
    }

    private void EnterStage(Stage next)
    {
        log.Debug("CharacterUpdate: {From} -> {To}", stage, next);
        stage          = next;
        stageStartedAt = DateTime.UtcNow;
    }

    private bool StageTimedOut(TimeSpan limit) => DateTime.UtcNow - stageStartedAt > limit;

    protected override void Next()
    {
        if (Current is not { } current) { End(finished: true); return; }
        if (PauseRequested) { Pause(null, error: false); return; }

        ItemStarted();
        loginSeen = infoReady = fcPointsReady = false;

        // Already on this one: no Login event would ever come
        if (Player.CurrentKey(objectTable) == current.Key)
        {
            Status   = "Saving the current character";
            saveTask = loginInfoHandler.QuickSaveAsync();
            EnterStage(Stage.Saving);
            return;
        }

        // Without this every character left would sit out its full login timeout
        if (!LifestreamIpc.IsLoaded()) { Pause("Lifestream is not loaded", error: true); return; }

        Status = "Logging in";
        EnterStage(Stage.Login);
        switcher.SwitchTo(current.Name, current.World);
    }

    protected override void OnSkipped() => skipped.Add($"{CurrentLabel}: skipped by hand");

    private void OnUpdate(IFramework _)
    {
        try
        {
            switch (stage)
            {
                case Stage.Saving:   HandleSaving();   break;
                case Stage.Login:    HandleLogin();    break;
                case Stage.Info:     HandleInfo();     break;
                case Stage.FcPoints: HandleFcPoints(); break;
            }
        }
        catch (Exception ex)
        {
            log.Error(ex, "CharacterUpdate: step {Stage} failed.", stage);
            Pause("something went wrong, see /xllog", error: true);
        }
    }

    private void HandleSaving()
    {
        if (saveTask is not { IsCompleted: true } task)
        {
            if (StageTimedOut(InfoTimeout)) SkipCurrent("saving took too long");
            return;
        }
        // Rethrows a failed save, which pauses the run
        if (task.GetAwaiter().GetResult()) Updated();
        else SkipCurrent("could not be saved here (visiting another world?)");
    }

    private void HandleLogin()
    {
        if (loginSeen)
        {
            Status = "Reading character info";
            EnterStage(Stage.Info);
        }
        // The switcher only drops this before a login when Lifestream refused the switch
        else if (!switcher.IsSwitching) Pause("the character switch failed, see /xllog", error: true);
        else if (StageTimedOut(LoginTimeout)) SkipCurrent("login took too long");
    }

    private void HandleInfo()
    {
        if (infoReady)
        {
            if (Player.CurrentKey(objectTable) is { } key && key != Current?.Key)
            {
                SkipCurrent("another character was logged in");
                return;
            }
            Status = "Waiting for FC points";
            EnterStage(Stage.FcPoints);
        }
        else if (StageTimedOut(InfoTimeout)) SkipCurrent("character info did not load");
    }

    // The FC window may still be open for its points; switching away mid-refresh would lose them. Everything
    // else is saved by now, so running out of time here still counts as updated.
    private void HandleFcPoints()
    {
        if (fcPointsReady || StageTimedOut(FcPointsTimeout)) Updated();
    }

    private void Updated()
    {
        updated++;
        ItemFinished();
        Next();
    }

    private void SkipCurrent(string reason)
    {
        log.Info("CharacterUpdate: skipped {Label}: {Reason}", CurrentLabel ?? "?", reason);
        skipped.Add($"{CurrentLabel}: {reason}");
        Done++;
        Next();
    }

    private void OnLogin() => loginSeen = true;

    // Before the login these can only be leftovers from the previous character
    private void OnInfoReady()     { if (loginSeen) infoReady     = true; }
    private void OnFcPointsReady() { if (loginSeen) fcPointsReady = true; }

    private void Subscribe()
    {
        framework.Update                 += OnUpdate;
        clientState.Login                += OnLogin;
        loginInfoHandler.OnInfoReady     += OnInfoReady;
        loginInfoHandler.OnFcPointsReady += OnFcPointsReady;
    }

    private void Unsubscribe()
    {
        framework.Update                 -= OnUpdate;
        clientState.Login                -= OnLogin;
        loginInfoHandler.OnInfoReady     -= OnInfoReady;
        loginInfoHandler.OnFcPointsReady -= OnFcPointsReady;
    }

    public void Dispose()
    {
        Unsubscribe();
        stage = Stage.Idle;
    }
}
