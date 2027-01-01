using System;
using Dalamud.Game.Addon.Lifecycle;
using Dalamud.Game.Addon.Lifecycle.AddonArgTypes;
using Dalamud.Hooking;
using Dalamud.Plugin.Services;
using FFXIVClientStructs.FFXIV.Client.LayoutEngine;
using FFXIVClientStructs.FFXIV.Client.UI.Agent;
using FFXIVClientStructs.FFXIV.Component.GUI;
using Lumina.Excel.Sheets;

namespace HoliestFluffiness.Handlers;

public sealed unsafe class LoginEnhancementHandler : IDisposable
{
    private delegate bool UpdateCharaSelectDelegate(AgentLobby* self, sbyte index, bool a2);
    private delegate void OpenLoginWaitDelegate    (AgentLobby* self, int position);

    private readonly Hook<UpdateCharaSelectDelegate>? charaSelectHook;
    private readonly Hook<OpenLoginWaitDelegate>?     loginWaitHook;

    private readonly Configuration   config;
    private readonly IAddonLifecycle addonLifecycle;
    private readonly IDataManager    dataManager;
    private readonly IPluginLog      log;

    private ushort currentTerritoryType;

    public LoginEnhancementHandler(Configuration config, IGameInteropProvider gameInterop,
        IAddonLifecycle addonLifecycle, IDataManager dataManager, IPluginLog log)
    {
        this.config         = config;
        this.addonLifecycle = addonLifecycle;
        this.dataManager    = dataManager;
        this.log            = log;

        addonLifecycle.RegisterListener(AddonEvent.PostSetup, AddonNames.Logo, OnLogoSetup);

        charaSelectHook = Hooks.TryCreate<UpdateCharaSelectDelegate>(
            (nint)AgentLobby.MemberFunctionPointers.UpdateCharaSelectDisplay, CharaSelectDetour, gameInterop, log,
            "LoginEnhancement: UpdateCharaSelectDisplay hook failed.", enable: false);

        loginWaitHook = Hooks.TryCreate<OpenLoginWaitDelegate>(
            (nint)AgentLobby.MemberFunctionPointers.OpenLoginWaitDialog, LoginWaitDetour, gameInterop, log,
            "LoginEnhancement: OpenLoginWaitDialog hook failed.", enable: false);

        SyncHooks();
        config.Saved += SyncHooks;
    }

    private void SyncHooks()
    {
        charaSelectHook.SetEnabled(config.PreloadTerritory);
        loginWaitHook.SetEnabled(config.PreloadTerritory);
        // Or turning it back on could preload the zone of someone you picked earlier
        if (!config.PreloadTerritory) currentTerritoryType = 0;
    }

    // ── Skip logo ─────────────────────────────────────────────────────────────

    private void OnLogoSetup(AddonEvent type, AddonArgs args)
    {
        if (!config.LoginSkipLogo) return;
        try
        {
            var addon = (AtkUnitBase*)args.Addon.Address;
            if (addon == null) return;
            Addons.FireIntCallback(addon, 0);
            addon->Hide(false, false, 1);
        }
        catch (Exception ex) { log.Warning(ex, "LoginEnhancement: skip logo failed."); }
    }

    // ── Track selected character territory (for preload) ──────────────────────

    private bool CharaSelectDetour(AgentLobby* self, sbyte index, bool a2)
    {
        var retVal = charaSelectHook!.Original(self, index, a2);
        try
        {
            if (index < 0) { currentTerritoryType = 0; return retVal; }

            var adjustedIndex = index >= 100 ? (sbyte)(index - 100) : index;
            var entry         = self->LobbyData.GetCharacterEntryByIndex(0, self->WorldIndex, adjustedIndex);
            if (entry != null)
                currentTerritoryType = entry->ClientSelectData.TerritoryType;
        }
        catch (Exception ex) { log.Debug(ex, "LoginEnhancement: chara select detour failed."); }
        return retVal;
    }

    // ── Preload territory ─────────────────────────────────────────────────────

    private void LoginWaitDetour(AgentLobby* self, int position)
    {
        loginWaitHook!.Original(self, position);
        try { PreloadCurrentTerritory(); }
        catch (Exception ex) { log.Debug(ex, "LoginEnhancement: preload territory failed."); }
    }

    private void PreloadCurrentTerritory()
    {
        if (currentTerritoryType == 0) return;

        var territoryId = (uint)currentTerritoryType;
        if (HousingDistricts.InteriorToOutdoor.TryGetValue(territoryId, out var outdoor))
            territoryId = outdoor;

        var ttRow = dataManager.GetExcelSheet<TerritoryType>().GetRowOrDefault(territoryId);
        if (ttRow == null) return;

        var bg = ttRow.Value.Bg.ToString();
        if (string.IsNullOrEmpty(bg)) return;

        LayoutWorld.UnloadPrefetchLayout();
        LayoutWorld.Instance()->LoadPrefetchLayout(2, bg, 40, 0, (ushort)territoryId, null, 0);
    }

    public void Dispose()
    {
        config.Saved -= SyncHooks;
        addonLifecycle.UnregisterListener(OnLogoSetup);
        charaSelectHook?.Dispose();
        loginWaitHook?.Dispose();
    }
}
