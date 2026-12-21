using System;
using System.Numerics;
using Dalamud.Game.ClientState.Conditions;
using Dalamud.Game.ClientState.Objects.Enums;
using Dalamud.Game.ClientState.Objects.Types;
using Dalamud.Plugin.Services;
using FFXIVClientStructs.FFXIV.Client.Game.Control;
using FFXIVClientStructs.FFXIV.Component.GUI;

namespace HoliestFluffiness.Handlers;

// "/hw ... bid[:fc|:private]": once Lifestream has brought the player to the plot, walks to the nearest
// placard, opens it, and with a buyer type also enters the lottery and clicks through the prompts after.
// Every step is started by that one command; any surprise stops the run and leaves the game as it is.
public sealed unsafe class PlacardBidHandler : IDisposable
{
    private enum Stage { Idle, WaitArrival, Approach, OpenBoard, ReadBoard, SelectBuyer, Confirm, AfterSubmit }

    private const string PlacardName      = "Placard";
    private const string EnterLotteryText = "Enter Lottery";
    private const string ConfirmText      = "Confirm";
    private const string PrivateEntryText = "Private Individual";
    private const string FcEntryText      = "Free Company";

    public const float PlacardSearchRange = 40f;
    private const float InteractRange      = 3.5f;

    private static readonly TimeSpan ArrivalTimeout   = TimeSpan.FromMinutes(5);
    private static readonly TimeSpan IdleBeforeArrive = TimeSpan.FromSeconds(1);
    private static readonly TimeSpan ApproachTimeout  = TimeSpan.FromSeconds(25);
    private static readonly TimeSpan StepTimeout      = TimeSpan.FromSeconds(10);
    private static readonly TimeSpan ClickInterval    = TimeSpan.FromMilliseconds(600);
    private static readonly TimeSpan TalkInterval     = TimeSpan.FromMilliseconds(400);
    private static readonly TimeSpan QuietToFinish    = TimeSpan.FromSeconds(2);

    private readonly CharacterSwitcher switcher;
    private readonly PointWalker       pointWalker;
    private readonly IFramework        framework;
    private readonly IClientState      clientState;
    private readonly IObjectTable      objectTable;
    private readonly ITargetManager    targetManager;
    private readonly ICondition        condition;
    private readonly IChatGui          chatGui;
    private readonly IPluginLog        log;

    private Stage stage = Stage.Idle;
    private DateTime stageStartedAt;
    private DateTime lastActionAt;
    private DateTime idleSince;
    // Set once Lifestream's own trip (not a character change) is seen running
    private bool tripStarted;

    // The plot asked for (null when the destination isn't a plain plot address) and the buyer to bid as
    // (null: just open the placard)
    private (string District, int Ward, int Plot)? targetPlot;
    private BidType? bidType;
    private IGameObject? placard;
    private bool confirmClicked;
    private DateTime lastTalkAt;
    // Told how the run ended: null when it got where it was going, otherwise why it stopped
    private Action<string?>? onDone;

    public bool IsRunning => stage != Stage.Idle;

    // The last run reached the plot without a Lifestream trip and then found no placard, or another plot's:
    // travelling to the plot properly may still work
    public bool LastStopNeedsTravel { get; private set; }
    private bool arrivedWithoutTrip;

    public PlacardBidHandler(CharacterSwitcher switcher, PointWalker pointWalker, IFramework framework,
        IClientState clientState, IObjectTable objectTable, ITargetManager targetManager, ICondition condition,
        IChatGui chatGui, IPluginLog log)
    {
        this.switcher      = switcher;
        this.pointWalker   = pointWalker;
        this.framework     = framework;
        this.clientState   = clientState;
        this.objectTable   = objectTable;
        this.targetManager = targetManager;
        this.condition     = condition;
        this.chatGui       = chatGui;
        this.log           = log;
    }

    // Call right after the travel is started, so the arrival wait sees it begin. With travel off the
    // player is already at the plot: no Lifestream trip is waited for.
    public void Start(string destination, BidType? type, Action<string?>? done = null, bool travel = true)
    {
        Stop();
        targetPlot = LifestreamDestination.ParsePlot(destination);
        bidType    = type;
        onDone     = done;
        LastStopNeedsTravel = false;
        arrivedWithoutTrip  = !travel;
        tripStarted = !travel;
        idleSince  = DateTime.UtcNow;
        EnterStage(Stage.WaitArrival);
        framework.Update += OnUpdate;
        log.Debug("PlacardBid: armed for {Dest} (plot {Plot}), type {Type}", destination, targetPlot?.ToString() ?? "unknown", type?.ToString() ?? "none");
    }

    // Stopped from outside (a new /hw, the ward info window): a waiting caller hears "stopped"
    public void Stop() => End("stopped");

    private void End(string? reason)
    {
        if (stage == Stage.Idle) return;
        framework.Update -= OnUpdate;
        pointWalker.Destination = null;
        stage          = Stage.Idle;
        placard        = null;
        confirmClicked = false;

        var done = onDone;
        onDone = null;
        done?.Invoke(reason);
    }

    private void Fail(string reason)
    {
        log.Info("PlacardBid: stopped: {Reason}", reason);
        // A caller waiting on the result reports it in its own words
        if (onDone == null) chatGui.PrintError($"[HF] Placard bid stopped: {reason}.");
        End(reason);
    }

    // No toast: the open placard or the lottery tracker's own toast already shows the result
    private void Finish(string message)
    {
        log.Debug("PlacardBid: {Message}", message);
        End(null);
    }

    private void EnterStage(Stage next)
    {
        log.Debug("PlacardBid: {From} -> {To}", stage, next);
        stage          = next;
        stageStartedAt = DateTime.UtcNow;
        lastActionAt   = DateTime.MinValue;
    }

    private bool StageTimedOut(TimeSpan limit) => DateTime.UtcNow - stageStartedAt > limit;

    private bool ReadyForAction(TimeSpan interval)
    {
        var now = DateTime.UtcNow;
        if (now - lastActionAt < interval) return false;
        lastActionAt = now;
        return true;
    }

    private void OnUpdate(IFramework _)
    {
        // Never let a step throw into the framework loop
        try
        {
            switch (stage)
            {
                case Stage.WaitArrival: HandleWaitArrival(); break;
                case Stage.Approach:    HandleApproach();    break;
                case Stage.OpenBoard:   HandleOpenBoard();   break;
                case Stage.ReadBoard:   HandleReadBoard();   break;
                case Stage.SelectBuyer: HandleSelectBuyer(); break;
                case Stage.Confirm:     HandleConfirm();     break;
                case Stage.AfterSubmit: HandleAfterSubmit(); break;
            }
        }
        catch (Exception ex)
        {
            log.Error(ex, "PlacardBid: step {Stage} failed.", stage);
            Fail("something went wrong, see /xllog");
        }
    }

    // ── Getting there ───────────────────────────────────────────────────────

    // Waits for the /li trip itself to start and then end, so the character switch, the login steps and the
    // pause before the teleport is sent never count as arriving
    private void HandleWaitArrival()
    {
        if (StageTimedOut(ArrivalTimeout)) { Fail(tripStarted ? "never arrived at the plot" : "Lifestream never started travelling"); return; }

        var now        = DateTime.UtcNow;
        var beforeTrip = switcher.IsSwitching || switcher.HasPendingTeleport || !clientState.IsLoggedIn;
        var busy       = LifestreamIpc.IsBusy();
        if (!beforeTrip && busy) tripStarted = true;
        // The login found the character already in the bid's ward, so no trip is coming
        if (!tripStarted && !beforeTrip && !busy && switcher.BidTeleportSkipped)
        {
            tripStarted        = true;
            arrivedWithoutTrip = true;
        }

        if (!tripStarted || beforeTrip || busy || Conditions.IsBetweenAreas(condition) || IsOccupied() ||
            !Player.TryGetLocal(objectTable, out _))
        {
            idleSince = now;
            return;
        }
        if (now - idleSince < IdleBeforeArrive) return;

        // Lifestream stopped somewhere else (a failed trip, or a mistyped address)
        if (targetPlot is { } plot &&
            HousingDistricts.TerritoryIds.TryGetValue(plot.District, out var territory) &&
            clientState.TerritoryType != territory)
        {
            Fail($"not in {plot.District} after travelling");
            return;
        }

        if (!Player.TryGetLocal(objectTable, out var player)) return;
        placard = GameObjects.FindNearest(objectTable, player.Position, PlacardSearchRange,
            o => o.ObjectKind == ObjectKind.EventObj && o.Name.TextValue.Equals(PlacardName, StringComparison.OrdinalIgnoreCase));
        if (placard == null)
        {
            LastStopNeedsTravel = arrivedWithoutTrip;
            Fail("no placard nearby");
            return;
        }

        targetManager.Target = placard;
        EnterStage(Stage.Approach);
    }

    private void HandleApproach()
    {
        if (StageTimedOut(ApproachTimeout)) { Fail("could not reach the placard"); return; }
        if (placard == null || !placard.IsValid()) { Fail("the placard disappeared"); return; }
        if (!Player.TryGetLocal(objectTable, out var player)) return;

        if (HorizontalDistance(player.Position, placard.Position) <= InteractRange)
        {
            pointWalker.Destination = null;
            EnterStage(Stage.OpenBoard);
            return;
        }

        if (pointWalker.Destination == null)
        {
            if (!pointWalker.IsAvailable) { Fail("walking is unavailable, move closer to the placard yourself"); return; }
            pointWalker.Destination = placard.Position;
        }
    }

    // ── The placard ─────────────────────────────────────────────────────────

    private void HandleOpenBoard()
    {
        if (StageTimedOut(StepTimeout)) { Fail("the placard did not open"); return; }
        if (Addons.GetVisibleAddon(AddonNames.HousingSignBoard) != null) { EnterStage(Stage.ReadBoard); return; }
        if (placard == null || !placard.IsValid()) { Fail("the placard disappeared"); return; }
        if (IsOccupied() || !ReadyForAction(TimeSpan.FromSeconds(1))) return;

        if (targetManager.Target?.Address != placard.Address) targetManager.Target = placard;
        TargetSystem.Instance()->InteractWithObject((FFXIVClientStructs.FFXIV.Client.Game.Object.GameObject*)placard.Address, false);
    }

    // The board fills in over a few frames, so it's re-read until the address shows up
    private void HandleReadBoard()
    {
        var board = Addons.GetVisibleAddon(AddonNames.HousingSignBoard);
        if (board == null) { Fail("the placard closed"); return; }

        var text     = HousingSignBoard.ReadAllText(board);
        var location = HousingSignBoard.ParseLocation(text);
        if (location == null)
        {
            if (StageTimedOut(StepTimeout)) Fail("could not read the placard's address");
            return;
        }

        if (targetPlot is { } want &&
            (location.Value.District != HousingDistricts.Normalize(want.District) || location.Value.Ward != want.Ward || location.Value.Plot != want.Plot))
        {
            LastStopNeedsTravel = arrivedWithoutTrip;
            Fail($"nearest placard is {location.Value.District} W{location.Value.Ward} P{location.Value.Plot}, not W{want.Ward} P{want.Plot}");
            return;
        }

        if (bidType == null)
        {
            Finish($"Placard open: {location.Value.District} W{location.Value.Ward} P{location.Value.Plot}");
            return;
        }

        var enter = Addons.FindButton(board, ComponentType.Button, EnterLotteryText);
        if (enter == null || !enter->IsEnabled)
        {
            // The button may appear a frame after the text; give it the step's time before calling it
            if (!StageTimedOut(TimeSpan.FromSeconds(2))) return;
            log.Debug("PlacardBid: board buttons: {Buttons}", Addons.DescribeButtons(board));
            Fail("this plot has no Enter Lottery button (already entered, sold, or results period)");
            return;
        }

        if (!ReadyForAction(ClickInterval)) return;
        Addons.ClickButton(board, enter);
        EnterStage(Stage.SelectBuyer);
    }

    private void HandleSelectBuyer()
    {
        if (StageTimedOut(StepTimeout)) { Fail("the buyer choice never appeared"); return; }

        // Plots open to only one kind of buyer skip the choice and go straight to the terms
        if (Addons.GetVisibleAddon(AddonNames.SelectYesNoTextScroll) != null) { EnterStage(Stage.Confirm); return; }
        if (!Addons.TryGetOpenSelectMenu(out var menu, out var entries)) return;

        var want  = bidType == BidType.FC ? FcEntryText : PrivateEntryText;
        var index = entries.FindIndex(e => e.Contains(want, StringComparison.OrdinalIgnoreCase));
        if (index < 0)
        {
            Fail($"no '{want}' option on this plot (options: {string.Join(", ", entries)})");
            return;
        }

        if (!ReadyForAction(ClickInterval)) return;
        Addons.FireIntCallback(menu, index);
        EnterStage(Stage.Confirm);
    }

    // Tick "I understand and wish to proceed", then Confirm
    private void HandleConfirm()
    {
        if (StageTimedOut(StepTimeout)) { Fail("the lottery terms never confirmed"); return; }

        var terms = Addons.GetVisibleAddon(AddonNames.SelectYesNoTextScroll);
        if (terms == null)
        {
            // Closed after Confirm: the submission messages follow
            if (confirmClicked) EnterStage(Stage.AfterSubmit);
            return;
        }

        // The terms name the buyer type: a single-type plot that skipped the choice must still match
        var prompt  = Addons.ReadAtkString(terms, 0);
        var isFc    = prompt.Contains("free company", StringComparison.OrdinalIgnoreCase);
        if (prompt.Length > 0 && isFc != (bidType == BidType.FC))
        {
            Fail($"this entry would be {(isFc ? "a free company" : "a private")} bid, not the one asked for");
            return;
        }

        if (!ReadyForAction(ClickInterval)) return;

        var checkbox = (AtkComponentCheckBox*)Addons.FindButton(terms, ComponentType.CheckBox);
        var confirm  = Addons.FindButton(terms, ComponentType.Button, ConfirmText);
        if (checkbox == null || confirm == null)
        {
            log.Debug("PlacardBid: terms buttons: {Buttons}", Addons.DescribeButtons(terms));
            Fail("could not find the terms checkbox or Confirm button");
            return;
        }

        if (!checkbox->IsChecked || !confirm->IsEnabled)
        {
            // Tick it, then replay its click so the window enables Confirm
            checkbox->AtkComponentButton.SetChecked(true);
            Addons.ClickButton(terms, &checkbox->AtkComponentButton);
            log.Debug("PlacardBid: ticked terms, checked={C} confirmEnabled={E}", checkbox->IsChecked, confirm->IsEnabled);
            return;
        }

        confirmClicked = true;
        Addons.ClickButton(terms, confirm);
    }

    // "You have submitted a lottery entry..." and the Estate tab hint: click through, done once quiet.
    // The lottery tracker records the bid from the chat line on its own.
    private void HandleAfterSubmit()
    {
        var now = DateTime.UtcNow;
        if (lastTalkAt < stageStartedAt) lastTalkAt = stageStartedAt;

        var talk = Addons.GetVisibleAddon(AddonNames.Talk);
        if (talk != null)
        {
            lastTalkAt = now;
            if (StageTimedOut(StepTimeout)) { Finish("Lottery entry submitted, close the last message yourself"); return; }
            if (talk->IsReady && ReadyForAction(TalkInterval)) Addons.ClickTalk(talk);
            return;
        }

        if (now - lastTalkAt > QuietToFinish) Finish("Lottery entry submitted");
    }

    // ── Helpers ─────────────────────────────────────────────────────────────

    private bool IsOccupied() =>
        condition[ConditionFlag.Occupied] || condition[ConditionFlag.OccupiedInEvent] ||
        condition[ConditionFlag.OccupiedInQuestEvent] || condition[ConditionFlag.Occupied33] ||
        condition[ConditionFlag.OccupiedInCutSceneEvent];

    private static float HorizontalDistance(Vector3 a, Vector3 b) =>
        Vector2.Distance(new Vector2(a.X, a.Z), new Vector2(b.X, b.Z));

    public void Dispose() => Stop();
}
