using System;
using System.Collections.Generic;
using System.Linq;
using Dalamud.Game.ClientState.Objects.Enums;
using Dalamud.Plugin.Services;
using FFXIVClientStructs.FFXIV.Client.Game;
using FFXIVClientStructs.FFXIV.Client.UI;

namespace HoliestFluffiness.Handlers;

// The two bulk runs in the Bids list, one placard after another (switching characters and travelling with
// Lifestream as needed):
// - Collect results visits every tracked bid and reads the result prompt that pops up on its own. A lost bid
//   takes the refund and moves on; a won bid pauses the run and calls the player back to claim it by hand.
// - Chain bids enters the lottery for each pasted /hw line, the same steps /hw ... bid:fc takes.
// Anything unexpected pauses the run, leaving the game as it is, with Retry or Skip to go on. The Bids section
// shows the progress and the buttons in place of its table while it runs.
public sealed unsafe class LotteryRunHandler : IDisposable
{
    private enum Stage { Idle, Placard, WaitResult, AfterRefund, Paused }

    private const string LostText = "better luck in the future";
    private const string WonText  = "winner";

    private static readonly TimeSpan ResultTimeout = TimeSpan.FromSeconds(6);
    private static readonly TimeSpan StepTimeout   = TimeSpan.FromSeconds(10);
    private static readonly TimeSpan ClickDelay    = TimeSpan.FromMilliseconds(600);
    private static readonly TimeSpan TalkInterval  = TimeSpan.FromMilliseconds(400);
    private static readonly TimeSpan QuietToFinish = TimeSpan.FromSeconds(2);

    // Enter is the buyer type to bid as on a chain line, null when collecting. Raw is the pasted line.
    private sealed record Visit(HousingBidRecord Bid, CharacterRecord Char, BidType? Enter = null, string? Raw = null)
    {
        public string Plot  => $"{Bid.District} W{Bid.Ward} P{Bid.Plot}";
        public string Label => $"{Char.Name}, {Plot}";
    }

    private readonly Configuration       config;
    private readonly CharacterDb         characterDb;
    private readonly CharacterSwitcher   switcher;
    private readonly PlacardBidHandler   placardBid;
    private readonly ClientWindowHandler clientWindow;
    private readonly IFramework          framework;
    private readonly IClientState        clientState;
    private readonly IObjectTable        objectTable;
    private readonly IChatGui            chatGui;
    private readonly IDataManager        dataManager;
    private readonly IPluginLog          log;

    private Stage stage = Stage.Idle;
    private DateTime stageStartedAt;
    private DateTime lastActionAt;
    private DateTime lastTalkAt;
    private List<Visit> visits = [];
    // The bid being worked on; everything before it is done
    private int index;
    private Visit? Current => index < visits.Count ? visits[index] : null;
    // The current bid already fell back to a Lifestream trip once
    private bool travelForced;
    private readonly List<string> won     = [];
    private readonly List<string> skipped = [];
    private readonly List<string> skippedRaw = [];

    // Time per refunded bid for the estimate, from the bid's start to the next one's, weighted toward recent
    // bids so a slowdown (login queues, congestion) shows up quickly. Won, failed and skipped bids don't count.
    private const double RecentWeight = 0.3;
    private DateTime bidStartedAt;
    private TimeSpan? averageBid;

    public LotteryRunKind Kind { get; private set; }
    public bool IsRunning => stage != Stage.Idle;
    public bool IsPaused  => stage == Stage.Paused;
    // Pause asked for: it takes effect once the current bid is done
    public bool PauseRequested { get; private set; }
    // Why the run paused, null when paused by hand
    public string? PauseReason { get; private set; }
    // Paused on a problem with the current bid: Retry and Skip make sense
    public bool PausedOnError { get; private set; }
    public string Status { get; private set; } = "";
    public int Done      => index;
    public int Total     => visits.Count;
    public int Refunded  { get; private set; }
    public int Placed    { get; private set; }
    public IReadOnlyList<string> Won => won;
    public string? CurrentCharacter => Current?.Char.Name;
    public string? CurrentPlot      => Current?.Plot;
    public LotteryRunResult? Result { get; private set; }

    // Average bid time for every bid left, less what the current one has already taken, once a bid has been
    // timed. Never below the bids after the current one, so a slow bid doesn't run the count down to zero.
    public TimeSpan? Remaining
    {
        get
        {
            if (averageBid is not { } avg) return null;
            var left = Total - Done;
            if (left <= 0) return TimeSpan.Zero;

            var estimate = avg * left;
            if (stage != Stage.Paused) estimate -= DateTime.UtcNow - bidStartedAt;
            var floor = avg * (left - 1);
            return estimate > floor ? estimate : floor;
        }
    }

    // Bumped whenever a bid is removed or placed, so the Bids list knows to reload
    public int Version { get; private set; }

    public LotteryRunHandler(Configuration config, CharacterDb characterDb, CharacterSwitcher switcher, PlacardBidHandler placardBid,
        ClientWindowHandler clientWindow, IFramework framework, IClientState clientState, IObjectTable objectTable, IChatGui chatGui, IDataManager dataManager, IPluginLog log)
    {
        this.config       = config;
        this.characterDb  = characterDb;
        this.switcher     = switcher;
        this.placardBid   = placardBid;
        this.clientWindow = clientWindow;
        this.framework    = framework;
        this.clientState  = clientState;
        this.objectTable  = objectTable;
        this.chatGui      = chatGui;
        this.dataManager  = dataManager;
        this.log          = log;
    }

    public void StartCollect()
    {
        if (IsRunning) return;

        var chars = characterDb.GetAll().ToDictionary(c => c.Key);
        var found = characterDb.GetAllBids()
            .Where(b => chars.ContainsKey(b.CharacterKey))
            .Select(b => new Visit(b, chars[b.CharacterKey]))
            .ToList();
        if (found.Count == 0) { chatGui.PrintError("[HF] No tracked bids with a known character to collect."); return; }

        // One character's bids back to back, the character with the oldest bid first; the logged in
        // character goes first so the run doesn't start with a switch away and back
        var currentKey = Player.CurrentKey(objectTable);
        Begin(LotteryRunKind.Collect, [.. found
            .GroupBy(v => v.Char.Key)
            .OrderBy(g => g.Key == currentKey ? 0 : 1)
            .ThenBy(g => g.Min(v => v.Bid.BidDate))
            .SelectMany(g => g.OrderBy(v => v.Bid.BidDate))]);
    }

    // Every non-empty line of a pasted chain, parsed like /hw would; lines starting with # are notes and skipped.
    // A character bidding twice as the same buyer type is flagged, the second entry would be refused anyway.
    internal List<ChainLine> ParseChain(string text)
    {
        var result = new List<ChainLine>();
        var seen   = new HashSet<(string, BidType)>();
        var lines  = text.Replace("\r", "").Split('\n');
        for (var i = 0; i < lines.Length; i++)
        {
            var line = lines[i].Trim();
            if (line.Length == 0 || line.StartsWith('#')) continue;

            var parsed = HwCommandLine.ParseBidLine(line, characterDb, dataManager, out var error);
            if (parsed != null && !seen.Add((parsed.Char.Key, parsed.Type)))
            {
                error  = $"{parsed.Char.Name} already has a {HwCommandLine.BidLabel(parsed.Type)} bid earlier in the list";
                parsed = null;
            }
            result.Add(new ChainLine(i + 1, line, parsed, error));
        }
        return result;
    }

    // In the pasted order: the plan decides who bids where and when
    internal void StartChain(IReadOnlyList<HwCommandLine.BidLine> lines)
    {
        if (IsRunning || lines.Count == 0) return;
        Begin(LotteryRunKind.Chain, [.. lines.Select(l => new Visit(
            new HousingBidRecord { CharacterKey = l.Char.Key, District = l.District, Ward = l.Ward, Plot = l.Plot, BidType = l.Type },
            l.Char, l.Type, l.Raw))]);
    }

    private void Begin(LotteryRunKind kind, List<Visit> list)
    {
        Kind           = kind;
        visits         = list;
        index          = 0;
        Refunded       = 0;
        Placed         = 0;
        averageBid     = null;
        PauseRequested = false;
        PauseReason    = null;
        PausedOnError  = false;
        Result         = null;
        won.Clear();
        skipped.Clear();
        skippedRaw.Clear();
        framework.Update += OnUpdate;
        log.Info("LotteryRun: {Kind} starting with {Count} bid(s).", kind, Total);
        Next();
    }

    // Finishes the bid in progress first; while waiting on a prompt that would be half a step
    public void RequestPause()
    {
        if (!IsRunning || IsPaused) return;
        PauseRequested = true;
    }

    // Retries the current bid after a problem, or goes on with the next one
    public void Resume()
    {
        if (!IsPaused) return;
        PauseRequested = false;
        PauseReason    = null;
        PausedOnError  = false;
        Next();
    }

    public void Skip()
    {
        if (!IsPaused || Current == null) return;
        skipped.Add(Current.Label);
        if (Current.Raw != null) skippedRaw.Add(Current.Raw);
        index++;
        Resume();
    }

    public void Stop() => End(finished: false);

    public void ClearResult() => Result = null;

    private void End(bool finished)
    {
        if (stage == Stage.Idle) return;
        framework.Update -= OnUpdate;
        stage = Stage.Idle;
        if (placardBid.IsRunning) placardBid.Stop();

        // Chain lines that never got a bid in: skipped ones, then whatever a Stop left unvisited
        var leftover = Kind == LotteryRunKind.Chain
            ? skippedRaw.Concat(visits.Skip(index).Select(v => v.Raw ?? "")).Where(l => l.Length > 0).ToList()
            : [];
        Result = new LotteryRunResult(Kind, finished, Total, Done, Kind == LotteryRunKind.Chain ? Placed : Refunded,
            [.. won], [.. skipped], leftover);

        var title   = Kind == LotteryRunKind.Chain ? "Chain bids" : "Lottery results";
        var summary = Kind == LotteryRunKind.Chain
            ? $"{Done}/{Total} line(s) done, {Placed} bid(s) placed"
            : $"{Done}/{Total} bid(s) checked, {Refunded} refund(s) taken" + (won.Count > 0 ? $", won: {string.Join("; ", won)}" : "");
        log.Info("LotteryRun: {Kind} {State}: {Summary}", Kind, finished ? "done" : "stopped", summary);
        chatGui.Print($"[HF] {title} {(finished ? "done" : "stopped")}: {summary}.");
        if (finished) Toasts.Show(title, summary + ".");
    }

    private void Pause(string? reason, bool error)
    {
        PauseRequested = false;
        PauseReason    = reason;
        PausedOnError  = error;
        Status         = "Paused";
        // Paused before stopping the placard step, so its "stopped" callback is ignored
        EnterStage(Stage.Paused);
        if (placardBid.IsRunning) placardBid.Stop();
        log.Info("LotteryRun: paused: {Reason}", reason ?? "by hand");
        if (error) chatGui.PrintError($"[HF] {(Kind == LotteryRunKind.Chain ? "Chain bids" : "Collecting lottery results")} paused: {reason}.");
    }

    private void EnterStage(Stage next)
    {
        log.Debug("LotteryRun: {From} -> {To}", stage, next);
        stage          = next;
        stageStartedAt = DateTime.UtcNow;
        lastActionAt   = DateTime.MinValue;
    }

    private bool StageTimedOut(TimeSpan limit) => DateTime.UtcNow - stageStartedAt > limit;

    // ── Getting to each placard ─────────────────────────────────────────────

    private void Next()
    {
        if (Current is not { } current) { End(finished: true); return; }
        if (PauseRequested) { Pause(null, error: false); return; }

        // A placard left open by a pause (Skip, Retry, Resume) would block the switch or the next trip
        var openBoard = Addons.GetVisibleAddon(AddonNames.HousingSignBoard);
        if (openBoard != null) openBoard->Close(true);

        EnterStage(Stage.Placard);
        bidStartedAt = DateTime.UtcNow;

        travelForced = false;
        if (IsInWardNearPlacard(current))
        {
            log.Debug("LotteryRun: in the ward of {Label}, walking to the nearest placard.", current.Label);
            Status = "Walking to the placard";
            placardBid.Start(Destination(current), current.Enter, OnPlacardDone, travel: false);
            return;
        }

        // Same as the bid list's own button: switching characters skips the teleport when the login lands
        // in the bid's ward
        if (Player.CurrentKey(objectTable) != current.Char.Key)
        {
            log.Debug("LotteryRun: switching for {Label}.", current.Label);
            Status = $"Switching to {current.Char.Name}";
            switcher.GoToBid(current.Char, current.Bid);
            placardBid.Start(Destination(current), current.Enter, OnPlacardDone);
            return;
        }
        Travel(current);
    }

    private static string Destination(Visit v) =>
        $"{v.Char.World}, {v.Bid.District}, ward {v.Bid.Ward}, plot {v.Bid.Plot}";

    private void Travel(Visit v)
    {
        log.Debug("LotteryRun: travelling for {Label}.", v.Label);
        Status = "Travelling to the plot";
        var dest = Destination(v);
        var note = v.Enter is { } type
            ? $"Chain bid {Done + 1}/{Total}: {HwCommandLine.BidLabel(type)}"
            : $"Collecting lottery result {Done + 1}/{Total}";
        switcher.GoToDestination(v.Char, dest, note);
        placardBid.Start(dest, v.Enter, OnPlacardDone);
    }

    // The bid's character, in its ward, with a placard in walking range. The placard handler checks it's the
    // right plot once it's open; a wrong one sends the run on with Lifestream instead.
    private bool IsInWardNearPlacard(Visit v)
    {
        if (Player.CurrentKey(objectTable) != v.Char.Key) return false;
        if (!Player.TryGetLocal(objectTable, out var player)) return false;

        var housing = HousingManager.Instance();
        if (housing == null || housing->GetCurrentWard() + 1 != v.Bid.Ward) return false;
        if (!HousingDistricts.TerritoryIds.TryGetValue(HousingDistricts.Normalize(v.Bid.District), out var territory) ||
            clientState.TerritoryType != territory) return false;

        return GameObjects.FindNearest(objectTable, player.Position, PlacardBidHandler.PlacardSearchRange,
            o => o.ObjectKind == ObjectKind.EventObj && o.Name.TextValue.Equals("Placard", StringComparison.OrdinalIgnoreCase)) != null;
    }

    private void OnPlacardDone(string? reason)
    {
        if (stage != Stage.Placard) return;
        if (reason != null && !travelForced && placardBid.LastStopNeedsTravel && Current is { } current)
        {
            travelForced = true;
            // Close the wrong plot's placard so Lifestream can move
            var board = Addons.GetVisibleAddon(AddonNames.HousingSignBoard);
            if (board != null) board->Close(true);
            Travel(current);
            return;
        }
        if (reason != null) { Pause(reason == "stopped" ? "the placard step was stopped" : reason, error: true); return; }

        if (Current is { Enter: not null } placed)
        {
            // The placard step clicked through the submission messages; the lottery tracker records the bid
            log.Info("LotteryRun: bid placed for {Label}.", placed.Label);
            var board = Addons.GetVisibleAddon(AddonNames.HousingSignBoard);
            if (board != null) board->Close(true);
            Placed++;
            Version++;
            TimeBid(DateTime.UtcNow - bidStartedAt);
            index++;
            Next();
            return;
        }

        Status = "Reading the result";
        EnterStage(Stage.WaitResult);
    }

    // ── The result ──────────────────────────────────────────────────────────

    private void OnUpdate(IFramework _)
    {
        try
        {
            switch (stage)
            {
                case Stage.WaitResult:  HandleWaitResult();  break;
                case Stage.AfterRefund: HandleAfterRefund(); break;
            }
        }
        catch (Exception ex)
        {
            log.Error(ex, "LotteryRun: step {Stage} failed.", stage);
            Pause("something went wrong, see /xllog", error: true);
        }
    }

    private void HandleWaitResult()
    {
        if (StageTimedOut(ResultTimeout))
        {
            Pause("no result prompt (results not out yet, or already collected)", error: true);
            return;
        }

        var yesno = (AddonSelectYesno*)Addons.GetVisibleAddon(AddonNames.SelectYesno);
        if (yesno == null || yesno->AtkUnitBase.AtkValuesCount < 1) return;
        var text = Addons.ReadAtkString(&yesno->AtkUnitBase.AtkValues[0]);
        if (text.Length == 0) return;

        if (text.Contains(WonText, StringComparison.OrdinalIgnoreCase) &&
            !text.Contains(LostText, StringComparison.OrdinalIgnoreCase))
        {
            OnWon(text);
            return;
        }

        if (!text.Contains(LostText, StringComparison.OrdinalIgnoreCase))
        {
            log.Info("LotteryRun: unknown prompt: {Text}", text);
            Pause("unexpected prompt, left open for you", error: true);
            return;
        }

        // Give the prompt a moment before answering, like a person would
        if (DateTime.UtcNow - stageStartedAt < ClickDelay) return;
        if (yesno->YesButton == null || !yesno->YesButton->IsEnabled) return;

        Addons.ClickButton(&yesno->AtkUnitBase, yesno->YesButton);
        var current = Current!;
        log.Info("LotteryRun: lost {Label}, took the refund.", current.Label);
        RemoveBid(current.Bid);
        Refunded++;
        Status = "Refund taken";
        EnterStage(Stage.AfterRefund);
    }

    // Clicks through any messages after the refund, closes the placard, then moves on once things are quiet
    private void HandleAfterRefund()
    {
        var now = DateTime.UtcNow;
        if (lastTalkAt < stageStartedAt) lastTalkAt = stageStartedAt;

        if (Addons.GetVisibleAddon(AddonNames.SelectYesno) != null)
        {
            lastTalkAt = now;
            if (StageTimedOut(StepTimeout)) Pause("the refund prompt did not close", error: true);
            return;
        }

        var talk = Addons.GetVisibleAddon(AddonNames.Talk);
        if (talk != null)
        {
            lastTalkAt = now;
            if (StageTimedOut(StepTimeout)) { Pause("a message after the refund did not close", error: true); return; }
            if (talk->IsReady && now - lastActionAt > TalkInterval)
            {
                lastActionAt = now;
                Addons.ClickTalk(talk);
            }
            return;
        }

        if (now - lastTalkAt < QuietToFinish) return;

        var board = Addons.GetVisibleAddon(AddonNames.HousingSignBoard);
        if (board != null) board->Close(true);
        TimeBid(DateTime.UtcNow - bidStartedAt);
        index++;
        Next();
    }

    // Never answers the prompt: claiming a plot stays a manual step. Resume goes on with the next bid.
    private void OnWon(string text)
    {
        var label = Current?.Label ?? "a plot";
        log.Info("LotteryRun: won {Label}: {Text}", label, text);
        won.Add(label);
        index++;

        if (config.LotteryWinSound)
            SoundEngine.PlayConfigured(config.LotteryWinSoundPath, SoundPaths.LotteryWon, config.LotteryWinSoundVolume);
        clientWindow.Flash();
        Toasts.Show("Lottery won!", $"{label}\nClaim the plot yourself, the run is paused.");
        chatGui.Print($"[HF] You won the lottery for {label}! The prompt is left open, claim the plot yourself.");
        Pause($"Won {label}! The prompt is left open: claim the plot yourself, then Resume.", error: false);
    }

    private void TimeBid(TimeSpan took) =>
        averageBid = averageBid is { } avg ? avg * (1 - RecentWeight) + took * RecentWeight : took;

    private void RemoveBid(HousingBidRecord bid)
    {
        // The lottery tracker may already have removed it from the refund prompt or chat line
        if (characterDb.GetBidsByCharacter(bid.CharacterKey).Exists(b => b.Id == bid.Id))
            characterDb.DeleteBid(bid.Id);
        Version++;
    }

    public void Dispose()
    {
        framework.Update -= OnUpdate;
        stage = Stage.Idle;
    }
}

public enum LotteryRunKind { Collect, Chain }

// One pasted chain line: Bid when it parsed, Error when it didn't. Number is the line in the pasted text.
internal sealed record ChainLine(int Number, string Text, HwCommandLine.BidLine? Bid, string? Error);

// Succeeded is refunds taken when collecting, bids placed when chaining. Leftover holds the chain lines that
// got no bid in (skipped or never reached), ready to copy back out.
public sealed record LotteryRunResult(LotteryRunKind Kind, bool Finished, int Total, int Checked, int Succeeded,
    IReadOnlyList<string> Won, IReadOnlyList<string> Skipped, IReadOnlyList<string> Leftover);
