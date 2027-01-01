using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using Dalamud.Game.ClientState.Conditions;
using Dalamud.Game.ClientState.Objects.Enums;
using Dalamud.Game.ClientState.Objects.Types;
using Dalamud.Hooking;
using Dalamud.Plugin.Services;
using FFXIVClientStructs.FFXIV.Client.Game;
using FFXIVClientStructs.FFXIV.Client.Game.Control;
using FFXIVClientStructs.FFXIV.Client.Game.UI;
using FFXIVClientStructs.FFXIV.Client.UI.Agent;
using FFXIVClientStructs.FFXIV.Component.GUI;

namespace HoliestFluffiness.Handlers;

// Captures per-plot ownership/price/availability for housing wards. In-memory only by design: never
// written to config or the database, and cleared on Dispose and on every login.
// Data arrives passively when the user opens a ward in HousingSelectBlock. Sweep and auto-sweep-all
// only run on an explicit button press and can be cancelled; auto-sweep never confirms travel into a ward.
public sealed unsafe class WardInfoHandler : IDisposable
{
    private static readonly TimeSpan SweepStepTimeout = TimeSpan.FromSeconds(4);
    private const int ConsecutiveMissLimit = 2;

    // Fixed walk order, so it doesn't depend on dictionary enumeration order
    private static readonly string[] AutoSweepDistricts = HousingDistricts.Names;

    private const string ResidentialDistrictEntryText = "Residential District Aethernet";
    private const string GoToSpecifiedWardEntryText    = "Go to specified ward. (Review Tabs)";

    // Teleports land well outside interact range on a big Aetheryte Plaza, so find, then approach
    private const float AetheryteSearchRange   = 30f;
    private const float AetheryteInteractRange = 10f;

    private static readonly TimeSpan AutoSweepTeleportTimeout = TimeSpan.FromSeconds(60);
    private static readonly TimeSpan AutoSweepApproachTimeout = TimeSpan.FromSeconds(30);
    private static readonly TimeSpan AutoSweepStepTimeout     = TimeSpan.FromSeconds(15);
    private static readonly TimeSpan AutoSweepMenuTimeout     = TimeSpan.FromSeconds(30);
    private static readonly TimeSpan AutoSweepRetryInterval   = TimeSpan.FromSeconds(1);
    // Settle time after reaching interact range (/automove drift) and after closing menus, before the next teleport
    private static readonly TimeSpan AutoSweepSettleDelay     = TimeSpan.FromSeconds(2);

    // Travel from a row click: how long to wait for the menus to go, and how long they must stay gone
    private static readonly TimeSpan MenuCloseTimeout  = TimeSpan.FromSeconds(8);
    private static readonly TimeSpan MenuCloseInterval = TimeSpan.FromMilliseconds(300);
    private static readonly TimeSpan MenuClosedSettle  = TimeSpan.FromMilliseconds(500);

    private enum AutoSweepStage { None, WaitForZoneChange, ApproachAetheryte, InteractWithAetheryte, SelectResidentialDistrict, SelectGoToWard, WaitForHousingMenu, SettleBeforeTeleport }

    private delegate void HandleHousingWardInfoDelegate(nint agentBase, nint housingWardInfoPtr);

    private readonly Hook<HandleHousingWardInfoDelegate>? wardInfoHook;
    private readonly Configuration config;
    private readonly IGameGui gameGui;
    private readonly IFramework framework;
    private readonly IPluginLog log;
    private readonly IObjectTable objectTable;
    private readonly ITargetManager targetManager;
    private readonly ICondition condition;
    private readonly IClientState clientState;

    private readonly Dictionary<(short WorldId, short TerritoryTypeId, short WardNumber), HousingWardInfo> cache = new();

    private int sweepNextIndex;
    private int sweepMissStreak;
    private int sweepExpectedWard = -1;
    private DateTime sweepStepSentAt;

    private Action? afterMenusClosed;
    private DateTime menuCloseRequestedAt;
    private DateTime menuCloseLastSentAt;
    private DateTime menusLastSeenAt;

    public bool IsSweeping { get; private set; }
    public int SweptCount { get; private set; }
    public int SweepTotal { get; private set; }

    // ── Auto-sweep-all state ────────────────────────────────────────────────
    private readonly List<string> autoSweepOrder = new();
    private int autoSweepDistrictIndex = -1;
    private AutoSweepStage autoSweepStage = AutoSweepStage.None;
    private DateTime autoSweepStageStartedAt;
    private DateTime autoSweepLastActionAt;
    private bool autoSweepSawBetweenAreas;
    // Started from an aetheryte the player was already near; a failure falls back to teleporting
    private bool autoSweepLocalStart;

    public bool IsAutoSweeping { get; private set; }
    public string? AutoSweepCurrentDistrict =>
        IsAutoSweeping && autoSweepDistrictIndex >= 0 && autoSweepDistrictIndex < autoSweepOrder.Count
            ? autoSweepOrder[autoSweepDistrictIndex]
            : null;

    // Lets the UI know which district/world is being browsed
    public LandIdent? LastLandIdent { get; private set; }
    private DateTime lastLandIdentAt = DateTime.MinValue;

    // Bumped on new ward data so the UI can keep its sort order when nothing changed
    public int Version { get; private set; }

    public WardInfoHandler(Configuration config, IGameInteropProvider gameInterop, IGameGui gameGui,
        IFramework framework, IPluginLog log, IObjectTable objectTable, ITargetManager targetManager,
        ICondition condition, IClientState clientState)
    {
        this.config        = config;
        this.gameGui       = gameGui;
        this.framework     = framework;
        this.log           = log;
        this.objectTable   = objectTable;
        this.targetManager = targetManager;
        this.condition     = condition;
        this.clientState   = clientState;

        // AgentHousingPortal::ReadPacket(this, packet); ClientStructs resolves it, so no sig of our own
        wardInfoHook = Hooks.TryCreate<HandleHousingWardInfoDelegate>(
            (nint)AgentHousingPortal.MemberFunctionPointers.ReadPacket, OnHousingWardInfo, gameInterop, log,
            "WardInfo: AgentHousingPortal.ReadPacket hook failed; ward capture disabled.",
            enable: config.WardInfoWindowEnabled);

        framework.Update  += OnUpdate;
        clientState.Login  += OnLogin;
        clientState.Logout += OnLogout;
        config.Saved       += OnConfigSaved;
    }

    // Each real relog/character switch starts clean; there is no per-character freshness tracking
    private void OnLogin() => ClearCache();

    // Stop any automation rather than carry its state into the next login
    private void OnLogout(int type, int code) => Reset();

    private void OnConfigSaved()
    {
        wardInfoHook.SetEnabled(config.WardInfoWindowEnabled);
        if (!config.WardInfoWindowEnabled) Reset();
    }

    private void Reset()
    {
        afterMenusClosed = null;
        if (IsAutoSweeping) CancelAutoSweepAll();
        if (IsSweeping) CancelSweep();
        ClearCache();
    }

    private void ClearCache()
    {
        cache.Clear();
        LastLandIdent = null;
        Version++;
    }

    private void OnHousingWardInfo(nint agentBase, nint dataPtr)
    {
        wardInfoHook!.Original(agentBase, dataPtr);

        try
        {
            var info = HousingWardInfo.Read(dataPtr);
            var key = (info.LandIdent.WorldId, info.LandIdent.TerritoryTypeId, info.LandIdent.WardNumber);
            cache[key] = info;
            LastLandIdent = info.LandIdent;
            lastLandIdentAt = DateTime.UtcNow;
            Version++;
            log.Debug("WardInfo: captured ward {Ward} territory {Territory} world {World}",
                info.LandIdent.WardNumber, info.LandIdent.TerritoryTypeId, info.LandIdent.WorldId);
        }
        catch (Exception ex)
        {
            log.Warning(ex, "WardInfo: failed to parse HousingWardInfo blob.");
        }
    }

    // Every (world, district) captured this session, for the /wardinfo picker
    public IEnumerable<(short WorldId, short TerritoryTypeId)> GetCachedDistricts() =>
        cache.Values.Select(i => (i.LandIdent.WorldId, i.LandIdent.TerritoryTypeId)).Distinct();

    public IEnumerable<(LandIdent Ward, PurchaseType Purchase, TenantType Tenant, HouseInfoEntry Plot, int PlotIndex)> GetPlots(short worldId, short territoryTypeId) =>
        EnumeratePlots(i => i.LandIdent.WorldId == worldId && i.LandIdent.TerritoryTypeId == territoryTypeId);

    // Backs the standalone viewer's "All indexes" option
    public IEnumerable<(LandIdent Ward, PurchaseType Purchase, TenantType Tenant, HouseInfoEntry Plot, int PlotIndex)> GetAllPlots() =>
        EnumeratePlots(null);

    private IEnumerable<(LandIdent Ward, PurchaseType Purchase, TenantType Tenant, HouseInfoEntry Plot, int PlotIndex)> EnumeratePlots(Func<HousingWardInfo, bool>? predicate)
    {
        foreach (var info in cache.Values)
        {
            if (predicate != null && !predicate(info)) continue;
            for (var i = 0; i < info.HouseInfoEntries.Length; i++)
                yield return (info.LandIdent, info.PurchaseType, info.TenantType, info.HouseInfoEntries[i], i);
        }
    }

    public int CapturedWardCount(short worldId, short territoryTypeId) =>
        cache.Values.Count(i => i.LandIdent.WorldId == worldId && i.LandIdent.TerritoryTypeId == territoryTypeId);

    // ── Manual-trigger sweep ────────────────────────────────────────────────
    // Clicks through the ward list currently shown by HousingSelectBlock. Button press only.

    public bool CanSweep => !IsSweeping && !IsAutoSweeping && GetAddon() != null;

    public void StartSweep()
    {
        var addon = GetAddon();
        if (addon == null || IsSweeping) return;

        sweepNextIndex        = 0;
        sweepMissStreak       = 0;
        sweepExpectedWard     = -1;
        SweptCount            = 0;
        SweepTotal            = GameConstants.WardsPerDistrict;
        IsSweeping            = true;

        FireNextWard(addon);
    }

    public void CancelSweep()
    {
        IsSweeping = false;
    }

    // ── Travel from a row click ─────────────────────────────────────────────

    // Lifestream can't travel while the aetheryte's menus hold the player, so close them and wait to be free.
    // Runs right away when no ward menu is open.
    public void RunOnceMenusClosed(Action action)
    {
        afterMenusClosed = null; // a newer click replaces one still waiting
        if (GetAddon() == null) { action(); return; }

        if (IsSweeping) CancelSweep();
        afterMenusClosed     = action;
        menuCloseRequestedAt = DateTime.UtcNow;
        menuCloseLastSentAt  = DateTime.MinValue;
        menusLastSeenAt      = DateTime.UtcNow;
    }

    private void HandleMenuClose()
    {
        var now = DateTime.UtcNow;
        if (now - menuCloseRequestedAt > MenuCloseTimeout)
        {
            log.Warning("WardInfo: the ward menu never closed; not travelling.");
            Toasts.Show("Ward Info", "Could not close the ward menu, so the trip was not started.");
            afterMenusClosed = null;
            return;
        }

        // Closing the ward menu can bring the aetheryte's own menu back, so keep closing until none is left
        var menuOpen = GetAddon() != null || Addons.TryGetOpenSelectMenu(out _, out _);
        if (menuOpen && now - menuCloseLastSentAt >= MenuCloseInterval)
        {
            menuCloseLastSentAt = now;
            CloseLingeringAutoSweepMenus();
        }

        if (menuOpen || IsOccupied()) { menusLastSeenAt = now; return; }
        if (now - menusLastSeenAt < MenuClosedSettle) return;

        var action = afterMenusClosed;
        afterMenusClosed = null;
        action?.Invoke();
    }

    private bool IsOccupied() =>
        condition[ConditionFlag.Occupied] || condition[ConditionFlag.OccupiedInEvent] ||
        condition[ConditionFlag.OccupiedInQuestEvent] || condition[ConditionFlag.Occupied33] ||
        condition[ConditionFlag.OccupiedInCutSceneEvent];

    private void OnUpdate(IFramework _)
    {
        if (afterMenusClosed != null)
        {
            HandleMenuClose();
            return;
        }

        if (IsAutoSweeping && autoSweepStage != AutoSweepStage.None)
        {
            HandleAutoSweepStage();
            return;
        }

        if (!IsSweeping) return;

        var addon = GetAddon();
        if (addon == null)
        {
            log.Debug("WardInfo: sweep aborted, addon closed.");
            IsSweeping = false;
            // The menu closed under us from outside the automation; stop rather than guess
            if (IsAutoSweeping)
            {
                log.Debug("WardInfo: auto-sweep-all aborted, menu closed unexpectedly.");
                IsAutoSweeping = false;
            }
            return;
        }

        // Fresh data for the ward we asked for: reset the miss streak and move on without waiting out the timeout
        if (LastLandIdent?.WardNumber == sweepExpectedWard && lastLandIdentAt >= sweepStepSentAt)
        {
            sweepMissStreak = 0;
            SweptCount++;
            AdvanceSweep(addon);
            return;
        }

        if (DateTime.UtcNow - sweepStepSentAt < SweepStepTimeout) return;

        sweepMissStreak++;
        SweptCount++;
        AdvanceSweep(addon);
    }

    private void AdvanceSweep(AtkUnitBase* addon)
    {
        if (!IsSweeping) return;

        if (sweepMissStreak >= ConsecutiveMissLimit || sweepNextIndex >= GameConstants.WardsPerDistrict)
        {
            log.Debug("WardInfo: sweep finished after {Count} wards.", SweptCount);
            IsSweeping = false;
            if (IsAutoSweeping) AdvanceAutoSweepDistrict();
            return;
        }

        FireNextWard(addon);
    }

    // ── Auto-sweep-all (standalone only) ────────────────────────────────────
    // Runs the manual sweep across every district, the way a player would: Telepo::Teleport to the gateway
    // aetheryte, interact, "Residential District Aethernet", "Go to specified ward", then stop when
    // HousingSelectBlock opens. Never confirms travel into a ward, and never restarts itself.

    public bool HasAutoSweepDistricts => AutoSweepDistricts.Any(IsAutoSweepDistrictEnabled);
    public bool CanAutoSweepAll => !IsSweeping && !IsAutoSweeping && HasAutoSweepDistricts;

    // Unticked districts are skipped entirely
    private bool IsAutoSweepDistrictEnabled(string district) => district switch
    {
        "Mist"              => config.WardInfoAutoSweepMist,
        "The Lavender Beds" => config.WardInfoAutoSweepLavenderBeds,
        "The Goblet"        => config.WardInfoAutoSweepGoblet,
        "Shirogane"         => config.WardInfoAutoSweepShirogane,
        "Empyreum"          => config.WardInfoAutoSweepEmpyreum,
        _                   => true,
    };

    public void StartAutoSweepAll()
    {
        if (!CanAutoSweepAll) return;

        autoSweepOrder.Clear();
        autoSweepOrder.AddRange(AutoSweepDistricts.Where(IsAutoSweepDistrictEnabled));

        IsAutoSweeping         = true;
        autoSweepDistrictIndex = -1;

        // Already near an aetheryte for an enabled district? Do that one first and save a teleport.
        var local = FindLocalStartDistrict();
        if (local != null)
        {
            autoSweepOrder.Remove(local);
            autoSweepOrder.Insert(0, local);
            autoSweepDistrictIndex = 0;
            autoSweepLocalStart    = true;
            log.Debug("WardInfo: auto-sweep-all starting with {District} from the nearby aetheryte, no teleport.", local);
            EnterAutoSweepStage(AutoSweepStage.ApproachAetheryte);
            return;
        }

        AdvanceAutoSweepDistrict();
    }

    private string? FindLocalStartDistrict()
    {
        if (!Player.TryGetLocal(objectTable, out var player)) return null;
        if (!TryFindNearbyAetheryte(player.Position, AetheryteSearchRange, out _)) return null;

        var territory = clientState.TerritoryType;
        return autoSweepOrder.FirstOrDefault(d =>
            HousingDistricts.GatewayTerritoryIds[d] == territory || HousingDistricts.TerritoryIds[d] == territory);
    }

    public void CancelAutoSweepAll()
    {
        if (!IsAutoSweeping) return;

        IsAutoSweeping  = false;
        autoSweepStage  = AutoSweepStage.None;
        GameCommands.StopAutoMove();
        if (IsSweeping) CancelSweep();
    }

    private void AdvanceAutoSweepDistrict()
    {
        if (!IsAutoSweeping) return;

        // A timed-out step may leave a menu open or automove running; both break the next teleport
        GameCommands.StopAutoMove();
        CloseLingeringAutoSweepMenus();
        autoSweepLocalStart = false;

        autoSweepDistrictIndex++;
        if (autoSweepDistrictIndex >= autoSweepOrder.Count)
        {
            log.Debug("WardInfo: auto-sweep-all finished.");
            IsAutoSweeping = false;
            autoSweepStage = AutoSweepStage.None;
            return;
        }

        // Teleporting in the same tick a menu was told to close is unreliable; let the close settle first
        EnterAutoSweepStage(AutoSweepStage.SettleBeforeTeleport);
    }

    private void HandleAutoSweepSettleBeforeTeleport()
    {
        if (DateTime.UtcNow - autoSweepStageStartedAt < AutoSweepSettleDelay) return;

        var district = autoSweepOrder[autoSweepDistrictIndex];
        log.Debug("WardInfo: auto-sweep-all teleporting to {District}'s gateway.", district);
        Telepo.Instance()->Teleport(HousingDistricts.GatewayAetheryteIds[district], 0);
        autoSweepSawBetweenAreas = false;
        EnterAutoSweepStage(AutoSweepStage.WaitForZoneChange);
    }

    private void EnterAutoSweepStage(AutoSweepStage stage)
    {
        autoSweepStage           = stage;
        autoSweepStageStartedAt  = DateTime.UtcNow;
        autoSweepLastActionAt    = DateTime.MinValue;
    }

    private void AbortAutoSweepDistrict(string reason)
    {
        var district = autoSweepOrder[autoSweepDistrictIndex];

        if (autoSweepLocalStart)
        {
            log.Warning("WardInfo: auto-sweep-all - {District}: {Reason} at the nearby aetheryte; teleporting instead.",
                district, reason);
            autoSweepLocalStart = false;
            GameCommands.StopAutoMove();
            CloseLingeringAutoSweepMenus();
            EnterAutoSweepStage(AutoSweepStage.SettleBeforeTeleport);
            return;
        }

        log.Warning("WardInfo: auto-sweep-all - {District}: {Reason}; skipping.", district, reason);
        AdvanceAutoSweepDistrict();
    }

    private void HandleAutoSweepStage()
    {
        switch (autoSweepStage)
        {
            case AutoSweepStage.WaitForZoneChange:         HandleAutoSweepWaitForZoneChange(); break;
            case AutoSweepStage.ApproachAetheryte:          HandleAutoSweepApproachAetheryte(); break;
            case AutoSweepStage.InteractWithAetheryte:      HandleAutoSweepInteractWithAetheryte(); break;
            case AutoSweepStage.SelectResidentialDistrict:  HandleAutoSweepSelectEntry(ResidentialDistrictEntryText, AutoSweepStage.SelectGoToWard); break;
            case AutoSweepStage.SelectGoToWard:             HandleAutoSweepSelectEntry(GoToSpecifiedWardEntryText, AutoSweepStage.WaitForHousingMenu); break;
            case AutoSweepStage.WaitForHousingMenu:         HandleAutoSweepWaitForHousingMenu(); break;
            case AutoSweepStage.SettleBeforeTeleport:       HandleAutoSweepSettleBeforeTeleport(); break;
        }
    }

    // Teleport is a cast, so wait to see BetweenAreas turn on before treating false as "arrived"
    private void HandleAutoSweepWaitForZoneChange()
    {
        if (DateTime.UtcNow - autoSweepStageStartedAt > AutoSweepTeleportTimeout)
        {
            AbortAutoSweepDistrict("timed out waiting for the teleport to complete");
            return;
        }

        var betweenAreas = Conditions.IsBetweenAreas(condition);
        if (betweenAreas) { autoSweepSawBetweenAreas = true; return; }
        if (!autoSweepSawBetweenAreas) return;
        if (!Player.TryGetLocal(objectTable, out _)) return;

        EnterAutoSweepStage(AutoSweepStage.ApproachAetheryte);
    }

    // Fresh teleports land out of interact range: target, lock on and /automove over, as Lifestream
    // does (WorldChange.LockOn/EnableAutomove)
    private void HandleAutoSweepApproachAetheryte()
    {
        if (DateTime.UtcNow - autoSweepStageStartedAt > AutoSweepApproachTimeout)
        {
            AbortAutoSweepDistrict("could not reach a nearby aetheryte");
            return;
        }

        if (!Player.TryGetLocal(objectTable, out var player)) return;
        if (!TryFindNearbyAetheryte(player.Position, AetheryteSearchRange, out var aetheryte)) return;

        if (Vector3.Distance(player.Position, aetheryte!.Position) < AetheryteInteractRange)
        {
            GameCommands.StopAutoMove();
            EnterAutoSweepStage(AutoSweepStage.InteractWithAetheryte);
            return;
        }

        if (DateTime.UtcNow - autoSweepLastActionAt < AutoSweepRetryInterval) return;
        autoSweepLastActionAt = DateTime.UtcNow;

        targetManager.Target = aetheryte;
        GameCommands.Execute("/lockon");
        GameCommands.Execute("/automove on");

        // After a moment, jump on each retry too; a small hop clears pillars, railings and stairs blocking /automove
        if (DateTime.UtcNow - autoSweepStageStartedAt > TimeSpan.FromSeconds(1))
            ActionManager.Instance()->UseAction(ActionType.GeneralAction, 2);
    }


    // InteractWithObject works at range, as in Lifestream's residential-district automation
    private void HandleAutoSweepInteractWithAetheryte()
    {
        if (DateTime.UtcNow - autoSweepStageStartedAt > AutoSweepStepTimeout)
        {
            AbortAutoSweepDistrict("lost the nearby aetheryte before interacting");
            return;
        }

        // Let /automove drift stop before the first interact attempt
        if (DateTime.UtcNow - autoSweepStageStartedAt < AutoSweepSettleDelay) return;

        if (Addons.TryGetOpenSelectMenu(out _, out _))
        {
            EnterAutoSweepStage(AutoSweepStage.SelectResidentialDistrict);
            return;
        }

        if (DateTime.UtcNow - autoSweepLastActionAt < AutoSweepRetryInterval) return;

        if (!Player.TryGetLocal(objectTable, out var player)) return;
        if (!TryFindNearbyAetheryte(player.Position, AetheryteInteractRange, out var aetheryte)) return;

        autoSweepLastActionAt = DateTime.UtcNow;
        targetManager.Target  = aetheryte;
        TargetSystem.Instance()->InteractWithObject((FFXIVClientStructs.FFXIV.Client.Game.Object.GameObject*)aetheryte!.Address, false);
    }

    private bool TryFindNearbyAetheryte(Vector3 playerPos, float maxDistance, out IGameObject? aetheryte)
    {
        aetheryte = GameObjects.FindNearest(objectTable, playerPos, maxDistance, o => o.ObjectKind == ObjectKind.Aetheryte);
        return aetheryte != null;
    }

    // Teleporting with a SelectString or HousingSelectBlock still open is unreliable; always runs before teleporting
    private void CloseLingeringAutoSweepMenus()
    {
        if (Addons.TryGetOpenSelectMenu(out var selectMenu, out _))
            selectMenu->Close(true);

        var housing = GetAddon();
        if (housing != null)
            housing->Close(true);
    }

    // Shared by both SelectString menus in the chain: waits for the entry text, fires the same callback a
    // click would, then advances.
    private void HandleAutoSweepSelectEntry(string entryText, AutoSweepStage nextStage)
    {
        if (DateTime.UtcNow - autoSweepStageStartedAt > AutoSweepStepTimeout)
        {
            AbortAutoSweepDistrict($"the '{entryText}' menu entry never appeared");
            return;
        }

        if (DateTime.UtcNow - autoSweepLastActionAt < AutoSweepRetryInterval) return;
        autoSweepLastActionAt = DateTime.UtcNow;

        if (!Addons.TryGetOpenSelectMenu(out var addon, out var entries))
        {
            log.Debug("WardInfo: auto-sweep-all - waiting for a menu with '{Entry}'; none open right now.", entryText);
            return;
        }

        // Contains, not Equals: entries carry a leading icon-payload glyph (mojibake under plain UTF8) and a
        // trailing period
        var index = entries.FindIndex(e => e.Contains(entryText, StringComparison.OrdinalIgnoreCase));

        // A housing ward's own aetheryte (local start from inside the district) may list
        // "Go to specified ward" straight away, without the Residential District submenu.
        if (index < 0 && nextStage == AutoSweepStage.SelectGoToWard)
        {
            index = entries.FindIndex(e => e.Contains(GoToSpecifiedWardEntryText, StringComparison.OrdinalIgnoreCase));
            if (index >= 0)
            {
                entryText = GoToSpecifiedWardEntryText;
                nextStage = AutoSweepStage.WaitForHousingMenu;
            }
        }

        if (index < 0)
        {
            log.Debug("WardInfo: auto-sweep-all - menu open but '{Entry}' not among: {Entries}",
                entryText, string.Join(" | ", entries));
            return; // stale popup mid-transition, or not open yet; keep waiting
        }

        Addons.FireIntCallback(addon, index);
        log.Debug("WardInfo: auto-sweep-all - clicked '{Entry}' (index {Index}).", entryText, index);

        EnterAutoSweepStage(nextStage);
    }

    private void HandleAutoSweepWaitForHousingMenu()
    {
        var targetTerritory = (short)HousingDistricts.TerritoryIds[autoSweepOrder[autoSweepDistrictIndex]];
        var addon = GetAddon();

        if (addon != null && LastLandIdent?.TerritoryTypeId == targetTerritory && lastLandIdentAt >= autoSweepStageStartedAt)
        {
            autoSweepStage = AutoSweepStage.None;
            StartSweep();
            return;
        }

        if (DateTime.UtcNow - autoSweepStageStartedAt > AutoSweepMenuTimeout)
            AbortAutoSweepDistrict("timed out waiting for the ward-select menu to open");
    }

    private void FireNextWard(AtkUnitBase* addon)
    {
        var index = sweepNextIndex++;
        sweepExpectedWard = index;
        sweepStepSentAt   = DateTime.UtcNow;

        if (!SelectWard(addon, index)) IsSweeping = false;
    }

    // Same synthetic addon interaction as Lifestream's TaskGoToResidentialDistrict.SelectWard:
    // [action type 1 = select ward, 0-based ward index]
    private bool SelectWard(AtkUnitBase* addon, int wardNumber)
    {
        try
        {
            Addons.FireIntCallback(addon, 1, wardNumber);
            return true;
        }
        catch (Exception ex)
        {
            log.Warning(ex, "WardInfo: FireCallback failed for ward index {Index}.", wardNumber);
            return false;
        }
    }

    private AtkUnitBase* GetAddon()
    {
        return Addons.GetVisibleAddon(AddonNames.HousingSelectBlock);
    }

    public void Dispose()
    {
        framework.Update  -= OnUpdate;
        clientState.Login  -= OnLogin;
        clientState.Logout -= OnLogout;
        config.Saved       -= OnConfigSaved;
        afterMenusClosed = null;
        IsSweeping = false;
        IsAutoSweeping = false;
        autoSweepStage = AutoSweepStage.None;
        cache.Clear();
        LastLandIdent = null;
        wardInfoHook?.Dispose();
    }
}
