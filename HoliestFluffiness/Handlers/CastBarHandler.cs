using System;
using Dalamud.Game.Addon.Lifecycle;
using Dalamud.Game.Addon.Lifecycle.AddonArgTypes;
using Dalamud.Hooking;
using Dalamud.Plugin.Services;
using FFXIVClientStructs.FFXIV.Client.Game;
using FFXIVClientStructs.FFXIV.Client.Game.Character;
using FFXIVClientStructs.FFXIV.Client.Game.UI;
using FFXIVClientStructs.FFXIV.Component.GUI;
using Lumina.Excel.Sheets;

namespace HoliestFluffiness.Handlers;

public sealed unsafe class CastBarHandler : IDisposable
{
    // Matches ActionManager.Delegates.OpenCastBar
    private delegate void OpenCastBarDelegate(ActionManager* self, BattleChara* character, ActionType actionType,
        uint actionId, uint spellId, uint extraParam, float castTimeElapsed, float castTimeTotal);

    private delegate bool TeleportDelegate(Telepo* self, uint aetheryteId, byte subIndex);

    private readonly Hook<OpenCastBarDelegate>? castBarOpenHook;
    private readonly Hook<TeleportDelegate>?    teleportHook;

    private readonly Configuration   config;
    private readonly IAddonLifecycle addonLifecycle;
    private readonly IDataManager    dataManager;
    private readonly IClientState    clientState;
    private readonly IPluginLog      log;

    private bool         isTeleportCast;
    private TeleportInfo teleportInfo;
    private bool         hasTeleportInfo;

    public CastBarHandler(Configuration config, IGameInteropProvider gameInterop,
        IAddonLifecycle addonLifecycle, IDataManager dataManager, IClientState clientState, IPluginLog log)
    {
        this.config         = config;
        this.addonLifecycle = addonLifecycle;
        this.dataManager    = dataManager;
        this.clientState    = clientState;
        this.log            = log;

        teleportHook = Hooks.TryCreate<TeleportDelegate>(
            (nint)Telepo.MemberFunctionPointers.Teleport, TeleportDetour, gameInterop, log,
            "CastBar: Teleport hook failed.", enable: false);

        castBarOpenHook = Hooks.TryCreate<OpenCastBarDelegate>(
            (nint)ActionManager.MemberFunctionPointers.OpenCastBar, OpenCastBarDetour, gameInterop, log,
            "CastBar: OpenCastBar hook failed.", enable: false);

        SyncHooks();
        config.Saved += SyncHooks;

        addonLifecycle.RegisterListener(AddonEvent.PreRefresh, AddonNames.CastBar, OnCastBarPreRefresh);
        clientState.TerritoryChanged += OnTerritoryChanged;
    }

    private void SyncHooks()
    {
        teleportHook.SetEnabled(config.CastBarAetheryteEnabled);
        castBarOpenHook.SetEnabled(config.CastBarAetheryteEnabled);
    }

    private bool TeleportDetour(Telepo* self, uint aetheryteId, byte subIndex)
    {
        // Never let our bookkeeping throw out of a detour; the game is on the other side.
        try
        {
            hasTeleportInfo = false;
            foreach (var info in self->TeleportList)
            {
                if (info.AetheryteId == aetheryteId && info.SubIndex == subIndex)
                {
                    teleportInfo    = info;
                    hasTeleportInfo = true;
                    break;
                }
            }
        }
        catch (Exception ex)
        {
            hasTeleportInfo = false;
            log.Debug(ex, "CastBar: teleport detour failed.");
        }
        return teleportHook!.Original(self, aetheryteId, subIndex);
    }

    private void OpenCastBarDetour(ActionManager* self, BattleChara* character, ActionType actionType,
        uint actionId, uint spellId, uint extraParam, float castTimeElapsed, float castTimeTotal)
    {
        isTeleportCast = actionType == ActionType.Action && actionId == 5;
        castBarOpenHook!.Original(self, character, actionType, actionId, spellId, extraParam, castTimeElapsed, castTimeTotal);
    }

    private void OnCastBarPreRefresh(AddonEvent type, AddonArgs args)
    {
        if (!config.CastBarAetheryteEnabled || !isTeleportCast || !hasTeleportInfo)
        {
            ClearState();
            return;
        }

        var name = ResolveAetheryteName(teleportInfo);
        if (!string.IsNullOrEmpty(name))
        {
            var castBarText = AtkStage.Instance()->GetStringArrayData(StringArrayType.CastBar);
            // SetValue is resolved by ClientStructs and throws when a patch breaks its sig
            try
            {
                if (castBarText != null)
                    castBarText->SetValue(0, name, false, true, false);
            }
            catch (InvalidOperationException ex)
            {
                FeatureFaults.Report("CastBar", ex, disabled: false);
                log.Warning(ex, "CastBar: StringArrayData.SetValue unresolved (ClientStructs sig broken by a patch).");
            }
        }

        ClearState();
    }

    private void ClearState()
    {
        isTeleportCast  = false;
        hasTeleportInfo = false;
    }

    private string? ResolveAetheryteName(TeleportInfo info)
    {
        try
        {
            var row = dataManager.GetExcelSheet<Aetheryte>().GetRowOrDefault(info.AetheryteId);
            if (row == null) return null;

            if (info.IsApartment)
                return GameData.AddonText(dataManager, 8518);

            if (info.IsSharedHouse)
            {
                var template = GameData.AddonText(dataManager, 8519) ?? "";
                return template
                    .Replace("%1", (info.Ward + 1).ToString())
                    .Replace("%2", (info.Plot + 1).ToString());
            }

            return row.Value.PlaceName.Value.Name.ExtractText();
        }
        catch (Exception ex)
        {
            log.Debug(ex, "CastBar: failed to resolve aetheryte name.");
            return null;
        }
    }

    private void OnTerritoryChanged(uint id) => ClearState();

    public void Dispose()
    {
        config.Saved -= SyncHooks;
        clientState.TerritoryChanged -= OnTerritoryChanged;
        addonLifecycle.UnregisterListener(OnCastBarPreRefresh);
        teleportHook?.Dispose();
        castBarOpenHook?.Dispose();
    }
}
