using System;
using System.Threading;
using System.Threading.Tasks;
using Dalamud.Game.Addon.Lifecycle;
using Dalamud.Game.Addon.Lifecycle.AddonArgTypes;
using Dalamud.Plugin.Services;
using FFXIVClientStructs.FFXIV.Client.UI.Agent;
using FFXIVClientStructs.FFXIV.Component.GUI;
using Lumina.Excel.Sheets;

namespace HoliestFluffiness.Handlers;

public sealed class CharaSelectHandler : IDisposable
{
    private readonly Configuration configuration;
    private readonly CharacterDb characterDb;
    private readonly IAddonLifecycle addonLifecycle;
    private readonly IDataManager dataManager;
    private readonly IFramework framework;
    private readonly IPluginLog log;
    private readonly NoKillHandler? noKillHandler;
    private readonly Action<string, string>? onAutoLogin;
    private CancellationTokenSource? autoLoginCts;

    public CharaSelectHandler(Configuration configuration, CharacterDb characterDb, IAddonLifecycle addonLifecycle, IDataManager dataManager, IFramework framework, IPluginLog log, NoKillHandler? noKillHandler = null, Action<string, string>? onAutoLogin = null)
    {
        this.configuration  = configuration;
        this.characterDb    = characterDb;
        this.addonLifecycle = addonLifecycle;
        this.dataManager    = dataManager;
        this.framework      = framework;
        this.log            = log;
        this.noKillHandler  = noKillHandler;
        this.onAutoLogin    = onAutoLogin;

        addonLifecycle.RegisterListener(AddonEvent.PostSetup,   AddonNames.CharaSelectListMenu, OnCharaSelectList);
        addonLifecycle.RegisterListener(AddonEvent.PostRefresh, AddonNames.CharaSelectListMenu, OnCharaSelectList);
        addonLifecycle.RegisterListener(AddonEvent.PostSetup,   AddonNames.Dialogue,             OnDialogueSetup);
    }

    private void OnCharaSelectList(AddonEvent type, AddonArgs args)
    {
        if (!configuration.CharactersDbEnabled) return;
        framework.RunOnFrameworkThread(ImportCharactersUnsafe);
    }

    private unsafe void ImportCharactersUnsafe()
    {
        var agent = AgentLobby.Instance();
        if (agent == null) return;

        ref var entries   = ref agent->LobbyData.CharaSelectEntries;
        var worldSheet    = dataManager.GetExcelSheet<World>();
        var worldCounters = new System.Collections.Generic.Dictionary<string, int>();
        var contentIds    = new System.Collections.Generic.List<(string, ulong)>();

        for (long i = 0; i < entries.LongCount; i++)
        {
            var entry = entries[i].Value;
            if (entry == null) continue;

            var name = entry->NameString;
            if (string.IsNullOrEmpty(name)) continue;

            var world = entry->HomeWorldNameString;
            if (string.IsNullOrEmpty(world)) continue;

            var dc = "";
            if (worldSheet?.GetRowOrDefault(entry->HomeWorldId) is { } worldRow)
                dc = DataCenters.NameFor(worldRow);

            worldCounters.TryAdd(world, 0);
            int slot = ++worldCounters[world];

            characterDb.UpsertSlot($"{name}@{world}", name, world, dc, slot);
            contentIds.Add(($"{name}@{world}", entry->ContentId));
        }

        // Names each character's FFXIV_CHR settings folder, so /hchr can find characters not logged in yet
        characterDb.SetContentIds(contentIds);
    }

    private void OnDialogueSetup(AddonEvent type, AddonArgs args)
    {
        if (noKillHandler == null) return;

        var isPending      = noKillHandler.PendingAutoLogin;
        var isRetry        = !isPending && noKillHandler.IsReconnecting;
        if (!isPending && !isRetry) return;

        var name  = noKillHandler.AutoLoginName;
        var world = noKillHandler.AutoLoginWorld;
        if (name == null || world == null) return;

        noKillHandler.ClearAutoLogin();
        // Identity only, compared by value later and never dereferenced
        var addr  = args.Addon.Address;
        // Retry dialogues (lobby 2002 etc) need a longer backoff before re-invoking Lifestream
        var delay = isRetry ? 5000 : 3000;

        Common.CancelAndDispose(ref autoLoginCts);
        var cts = new CancellationTokenSource();
        autoLoginCts = cts;
        var token = cts.Token; // a later call can dispose cts before this task first runs

        Task.Run(async () =>
        {
            try
            {
                await Task.Delay(500, token);
                await framework.RunOnFrameworkThread(() => DismissDialogueUnsafe(addr));
                await Task.Delay(delay, token);
            }
            catch (OperationCanceledException) { return; }
            catch (Exception ex)
            {
                // Unobserved task, so without this the auto-login retry fails silently
                log.Warning(ex, "[HF] CharaSelect: auto-login dismiss failed.");
                return;
            }
            onAutoLogin?.Invoke(name, world);
        });
    }

    // Looked up fresh, since a pointer kept from setup may be freed if the dialogue closed meanwhile
    private unsafe void DismissDialogueUnsafe(nint expected)
    {
        var stage = AtkStage.Instance();
        if (stage == null) return;
        var addon = stage->RaptureAtkUnitManager->GetAddonByName(AddonNames.Dialogue);
        // A different Dialogue opened since setup isn't ours to click
        if (addon == null || (nint)addon != expected || !addon->IsReady) return;

        var btn = addon->GetComponentButtonById(4);
        if (btn == null) return;

        if (btn->AtkComponentBase.OwnerNode == null) return;
        Common.ClickButton(addon, btn);
    }

    public void Dispose()
    {
        addonLifecycle.UnregisterListener(AddonEvent.PostSetup,   AddonNames.CharaSelectListMenu, OnCharaSelectList);
        addonLifecycle.UnregisterListener(AddonEvent.PostRefresh, AddonNames.CharaSelectListMenu, OnCharaSelectList);
        addonLifecycle.UnregisterListener(AddonEvent.PostSetup,   AddonNames.Dialogue,             OnDialogueSetup);
        Common.CancelAndDispose(ref autoLoginCts);
    }
}
