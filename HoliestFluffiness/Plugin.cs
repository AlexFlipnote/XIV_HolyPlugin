using System;
using System.Collections.Generic;
using System.IO;
using System.Reflection;
using Dalamud.Game.Addon.Lifecycle;
using Dalamud.Game.Addon.Lifecycle.AddonArgTypes;
using Dalamud.Hooking;
using Dalamud.Interface;
using Dalamud.Interface.GameFonts;
using Dalamud.Interface.Textures;
using Dalamud.Interface.Windowing;
using Dalamud.IoC;
using Dalamud.Plugin;
using Dalamud.Plugin.Services;
using FFXIVClientStructs.FFXIV.Client.UI.Agent;
using HoliestFluffiness.Handlers;
using HoliestFluffiness.Windows;

namespace HoliestFluffiness;

public sealed partial class Plugin : IDalamudPlugin
{
    [PluginService] private IDalamudPluginInterface PluginInterface { get; init; } = null!;
    [PluginService] private IClientState ClientState { get; init; } = null!;
    [PluginService] private IChatGui ChatGui { get; init; } = null!;
    [PluginService] private IFramework Framework { get; init; } = null!;
    [PluginService] private IPluginLog Log { get; init; } = null!;
    [PluginService] private ICommandManager CommandManager { get; init; } = null!;
    [PluginService] private IObjectTable ObjectTable { get; init; } = null!;
    [PluginService] private ICondition Condition { get; init; } = null!;
    [PluginService] private IAddonLifecycle AddonLifecycle { get; init; } = null!;
    [PluginService] private IAddonEventManager AddonEventManager { get; init; } = null!;
    [PluginService] private IDataManager DataManager { get; init; } = null!;
    [PluginService] private ITitleScreenMenu TitleScreenMenu { get; init; } = null!;
    [PluginService] private ITextureProvider TextureProvider { get; init; } = null!;
    [PluginService] private IGameInteropProvider GameInterop { get; init; } = null!;
    [PluginService] private IDtrBar DtrBar { get; init; } = null!;
    [PluginService] private ISigScanner SigScanner { get; init; } = null!;
    [PluginService] private IGameConfig GameConfig { get; init; } = null!;
    [PluginService] private IGameGui GameGui { get; init; } = null!;
    [PluginService] private IPartyList PartyList { get; init; } = null!;
    [PluginService] private ITargetManager TargetManager { get; init; } = null!;
    [PluginService] private IFlyTextGui FlyTextGui { get; init; } = null!;
    [PluginService] private IToastGui ToastGui { get; init; } = null!;
    [PluginService] private INamePlateGui NamePlateGui { get; init; } = null!;
    [PluginService] private IFateTable FateTable { get; init; } = null!;
    [PluginService] private IDutyState DutyState { get; init; } = null!;
    [PluginService] private IContextMenu ContextMenu { get; init; } = null!;

    private readonly Configuration configuration;
    private readonly WindowSystem windowSystem = new("HoliestFluffiness");

    // Everything with a Dispose, in creation order; disposed in reverse so dependents go before what they use
    private readonly List<IDisposable> owned = [];

    // Referenced after construction (commands, events, UI hooks); everything else is a constructor local
    private readonly CharacterDb characterDb;
    private readonly ClientWindowHandler clientWindow;
    private readonly CharacterSwitcher switcher;
    private readonly PlacardBidHandler placardBidHandler;
    private readonly ConfigWindow configWindow;
    private readonly NoKillHandler noKillHandler;
    private readonly NoKillWindow noKillWindow;
    private readonly CharacterPickerWindow charPickerWindow;
    private readonly NotesHandler notesHandler;
    private readonly NotesWindow notesWindow;
    private readonly AddressWindow addressWindow;
    private readonly NotePreviewWindow notePreviewWindow;
    private readonly ReadyCheckHandler readyCheckHandler;
    private readonly FoodCheckHandler foodCheckHandler;
    private readonly AddressTravelHandler addressTravelHandler;
    private readonly WardInfoWindow wardInfoWindow;
    private readonly HouseReminderHandler houseReminderHandler;
    private readonly CharacterFolderWindow characterFolderWindow;
    private readonly CharacterFolderHandler characterFolderHandler;
    private readonly NearbyWindow nearbyWindow;
    private readonly NearbyMapOverlay nearbyMap;
    private readonly NearbySelection nearbySelection;
    private readonly PatWindow patWindow;
    private readonly FateListWindow fateListWindow;
    private readonly CommandListWindow commandListWindow;
    private readonly AliasHandler aliasHandler;
    private readonly WotsitHandler wotsitHandler;
    private readonly PingChartWindow pingChartWindow;
    private readonly ProcessMonitorWindow processMonitorWindow;
    private readonly MediaHandler mediaHandler;
    private readonly MediaWindow mediaWindow;
    private readonly MediaExpBarHandler mediaExpBarHandler;

    private IReadOnlyTitleScreenMenuEntry? titleMenuEntry;
    private readonly ISharedImmediateTexture? titleMenuIcon;

    private unsafe delegate void InitiateReadyCheckDelegate(AgentReadyCheck* self);
    private readonly Hook<InitiateReadyCheckDelegate>? readyCheckHook;

    private T Own<T>(T disposable) where T : IDisposable
    {
        owned.Add(disposable);
        return disposable;
    }

    public Plugin()
    {
        try
        {
            configuration = PluginInterface.GetPluginConfig() as Configuration ?? new Configuration();
            configuration.Initialize(PluginInterface);
            Theme.Config = configuration;
            Theme.Sync();
            SoundEngine.Initialize(Log, PluginInterface.AssemblyLocation.DirectoryName!);
            LifestreamIpc.Initialize(PluginInterface);

            clientWindow = Own(new ClientWindowHandler(configuration, Framework, ObjectTable, ChatGui, Condition));
            characterDb  = Own(new CharacterDb(Path.Combine(PluginInterface.GetPluginConfigDirectory(), "storage.db")));
            configuration.Migrate(characterDb.GetAllNotes().Count > 0);

            notesHandler      = Own(new NotesHandler(configuration, characterDb, ClientState, Condition, ObjectTable, DataManager, Framework, DutyState));
            notePreviewWindow = new NotePreviewWindow();
            notesWindow       = new NotesWindow(characterDb, notesHandler, DataManager, notePreviewWindow);
            notesHandler.RequestShowPreview       += OnRequestShowNotePreview;
            notesHandler.RequestUpdateDutyPreview += OnRequestUpdateDutyPreview;

            // Character switching and the login sequence
            var accessoryHandler = new AccessoryHandler(configuration, ChatGui, Framework, ObjectTable);
            var loginInfoWindow  = new LoginInfoWindow(() => OpenConfig(ConfigSection.Characters), () => configuration.CharactersDbEnabled);
            var loginInfoHandler = new LoginInfoHandler(configuration, ChatGui, Framework, ObjectTable, Condition, loginInfoWindow, characterDb, Log);
            noKillHandler        = Own(new NoKillHandler(configuration, GameInterop, Log));
            noKillHandler.OnLobbyError += OnNoKillLobbyError;
            switcher = Own(new CharacterSwitcher(configuration, characterDb, loginInfoHandler, loginInfoWindow, accessoryHandler,
                noKillHandler, Framework, ClientState, ObjectTable, Condition, ChatGui, CommandManager, Log));
            var characterUpdateHandler = Own(new CharacterUpdateHandler(switcher, loginInfoHandler, Framework, ClientState, ObjectTable, ChatGui, Log));
            noKillWindow     = new NoKillWindow();
            charPickerWindow = new CharacterPickerWindow(switcher.SwitchTo);
            Own(new CharaSelectHandler(configuration, characterDb, AddonLifecycle, DataManager, Framework, Log, noKillHandler, switcher.SwitchTo));

            // Client
            var physicsHandler           = Own(new PhysicsHandler(configuration, Framework, GameInterop, Log));
            var antiAfkHandler           = Own(new AntiAfkHandler(configuration, Framework, ObjectTable, Log, clientWindow.Handle));
            var fastMouseClickFixHandler = Own(new FastMouseClickFixHandler(configuration, SigScanner, Log));
            var clientTweaksHandler      = Own(new ClientTweaksHandler(configuration, AddonLifecycle, Framework, clientWindow.Handle, ClientState));
            var renderingHandler         = Own(new RenderingHandler(configuration, Framework, Condition, GameInterop, PluginInterface, Log));
            Own(new DynamicTravelerHandler(configuration, NamePlateGui, DataManager, Log));
            Own(new DrawSheatheHandler(configuration, GameInterop, Framework, ObjectTable, Log));
            Own(new LootFadeHandler(configuration, AddonLifecycle));
            Own(new BlacklistMenuHandler(configuration, ContextMenu, ObjectTable, TargetManager));
            Own(new DutyTimerHandler(configuration, AddonLifecycle, DataManager));
            Own(new QueueTimerHandler(configuration, AddonLifecycle, Log));
            Own(new CastBarHandler(configuration, GameInterop, AddonLifecycle, DataManager, ClientState, Log));
            Own(new LoginEnhancementHandler(configuration, GameInterop, AddonLifecycle, DataManager, Log));

            // Party overlays
            readyCheckHandler        = Own(new ReadyCheckHandler(configuration, GameInterop, ClientState, ChatGui, Framework, ObjectTable, Log));
            var readyCheckOverlay    = Own(new ReadyCheckOverlay(configuration, readyCheckHandler, GameGui, TextureProvider, DataManager));
            var raiseCleanseOverlay  = new RaiseCleanseOverlay(configuration, GameGui, ObjectTable, ClientState, DataManager);
            foodCheckHandler         = Own(new FoodCheckHandler(configuration, PartyList, ObjectTable, ClientState, ChatGui, DataManager, Framework, GameInterop, Log));
            var foodCheckOverlay     = new FoodCheckOverlay(configuration, foodCheckHandler, GameGui);
            readyCheckHandler.ReadyCheckEnded  += foodCheckHandler.Invalidate;
            foodCheckHandler.CountdownStarted  += OnCountdownStarted;
            var hideMpBarsHandler    = Own(new HideMpBarsHandler(configuration, AddonLifecycle, ClientState, ObjectTable, DataManager));

            // Server info bar
            var serverInfoHandler = Own(new ServerInfoHandler(configuration, DtrBar, Framework, ClientState, ObjectTable, Log));
            serverInfoHandler.SetFpsLimiter(Own(new FpsLimiterHandler(configuration, Framework, ObjectTable)));
            var locationDtrHandler = Own(new LocationDtrHandler(configuration, DtrBar, Framework, ClientState, DataManager));

            // Housing
            Own(new HousingLotteryHandler(configuration, characterDb, AddonLifecycle, AddonEventManager, ObjectTable, ChatGui, Log));
            var wardInfoHandler        = Own(new WardInfoHandler(configuration, GameInterop, GameGui, Framework, Log, ObjectTable, TargetManager, Condition, ClientState));
            var pointWalker            = Own(new PointWalker(ObjectTable, GameConfig, SigScanner, GameInterop, Log));
            var apartmentSweepHandler  = Own(new ApartmentSweepHandler(configuration, PluginInterface, GameGui, Framework, AddonLifecycle, ClientState, ObjectTable, TargetManager, Condition, DataManager, pointWalker, Log));
            placardBidHandler          = Own(new PlacardBidHandler(switcher, pointWalker, Framework, ClientState, ObjectTable, TargetManager, Condition, ChatGui, Log));
            var apartmentSweepWindow   = new ApartmentSweepWindow(apartmentSweepHandler);
            houseReminderHandler       = Own(new HouseReminderHandler(configuration, characterDb, Framework, ClientState, ObjectTable, Condition, Log));
            var houseReminderWindow    = new HouseReminderWindow(houseReminderHandler, rec => switcher.GoToDestination(rec, "home"),
                                             () => Player.CurrentKey(ObjectTable), switcher.BusyReason);
            addressTravelHandler       = new AddressTravelHandler(characterDb, ChatGui, switcher.Teleport, LifestreamIpc.IsBusy);
            wardInfoWindow             = new WardInfoWindow(configuration, wardInfoHandler, apartmentSweepHandler, GameGui, DataManager, switcher.Teleport, LifestreamIpc.IsBusy,
                                             dest => { if (dest == null) placardBidHandler.Stop(); else placardBidHandler.Start(dest, null); });
            var lotteryRunHandler  = Own(new LotteryRunHandler(configuration, characterDb, switcher, placardBidHandler, clientWindow, Framework, ClientState, ObjectTable, ChatGui, DataManager, Log));
            var lotterySaleWindow      = new LotterySaleWindow(configuration, characterDb, ObjectTable, () => placardBidHandler.IsRunning || lotteryRunHandler.IsRunning);
            addressWindow              = new AddressWindow(characterDb, addressTravelHandler.Travel);
            var estateQuickAddWindow   = new EstateQuickAddWindow(configuration, characterDb, GameGui,
                                             addressWindow.ShowNew,
                                             addressWindow.ShowEdit);

            // Character folder
            characterFolderHandler     = Own(new CharacterFolderHandler(configuration, characterDb, Framework, ClientState, ObjectTable, Log, ChatGui,
                                             PluginInterface.GetPluginConfigDirectory()));
            characterFolderWindow      = new CharacterFolderWindow(configuration, characterFolderHandler, characterDb);

            // Social
            var nearbyHandler = Own(new NearbyHandler(configuration, ObjectTable, Framework, PartyList, TargetManager));
            serverInfoHandler.SetNearbyHandler(nearbyHandler);
            nearbySelection = new NearbySelection(ObjectTable, TargetManager);
            nearbyWindow = new NearbyWindow(configuration, nearbyHandler, ObjectTable, TargetManager, Condition, GameGui, ClientState, nearbySelection);
            nearbyHandler.ShouldRun    = () => !ClientState.IsPvP && (nearbyWindow.IsOpen || configuration.NearbyDtrEnabled || configuration.NearbyMinimapAny);
            nearbyMap = new NearbyMapOverlay(configuration, nearbyHandler, nearbySelection, ObjectTable, Condition, ClientState);
            nearbyHandler.DetailWanted = () => nearbyWindow.IsOpen;
            Own(new CommendationHandler(configuration, ClientState, Framework, PartyList));
            var doorbellHandler = Own(new DoorbellHandler(configuration, ClientState, ObjectTable, Framework, ChatGui));

            // Combat
            var combatHitHandler = Own(new CombatHitHandler(configuration, FlyTextGui, ObjectTable, GameInterop, Log));
            var actionFadeHandler = Own(new ActionFadeHandler(configuration, GameInterop, Framework, ObjectTable, DataManager, Log));
            var repairHandler    = Own(new RepairHandler(configuration, SigScanner, GameInterop, AddonLifecycle, ClientState, Log));
            var pvpKillHandler   = Own(new PvpKillHandler(configuration, ClientState, ObjectTable, Framework, GameInterop, Log));
            var calloutFont      = Own(PluginInterface.UiBuilder.FontAtlas.NewGameFontHandle(new GameFontStyle(GameFontFamily.TrumpGothic, 68f)));
            var pvpKillOverlay   = new PvpKillOverlay(configuration, pvpKillHandler, calloutFont);

            // Pats
            var patHandler = Own(new PatHandler(configuration, characterDb, ClientState, ObjectTable, Framework, FlyTextGui, ToastGui, GameInterop, Log,
                                     Path.Combine(PluginInterface.ConfigDirectory.Parent!.FullName, "PatMe.json")));
            var patOverlay = new PatOverlay(configuration, patHandler, calloutFont, ObjectTable, GameGui);
            patWindow      = new PatWindow(patHandler);

            // Media
            mediaHandler       = Own(new MediaHandler(configuration, Log));
            mediaWindow        = Own(new MediaWindow(mediaHandler, TextureProvider));
            mediaExpBarHandler = Own(new MediaExpBarHandler(configuration, mediaHandler, AddonLifecycle, GameGui, Framework));
            mediaExpBarHandler.SetClickAction(() => CommandManager.ProcessCommand(MediaCommand));
            var mediaDtrHandler = Own(new MediaDtrHandler(configuration, mediaHandler, DtrBar, Framework, ClientState));
            mediaDtrHandler.SetClickAction(() => CommandManager.ProcessCommand(MediaCommand));

            // Tools
            fateListWindow       = new FateListWindow(FateTable, TextureProvider);
            aliasHandler         = Own(new AliasHandler(configuration, CommandManager, DataManager, Framework, ClientState, Condition, ChatGui));
            wotsitHandler        = Own(new WotsitHandler(configuration, PluginInterface, Framework, Log));
            var aliasEditWindow  = new AliasEditWindow(configuration, aliasHandler);
            commandListWindow    = new CommandListWindow(() => [.. commands, .. aliasHandler.Commands]);
            pingChartWindow      = new PingChartWindow(serverInfoHandler);
            var fpsChartWindow   = new FpsChartWindow(serverInfoHandler);
            var processMonitor   = Own(new ProcessMonitorHandler(PluginInterface, Condition, Log));
            processMonitorWindow = new ProcessMonitorWindow(configuration, processMonitor, SigScanner, PluginInterface);
            serverInfoHandler.SetNearbyClickAction(() => CommandManager.ProcessCommand(NearbyCommand));
            serverInfoHandler.SetPingClickAction(pingChartWindow.Toggle);
            serverInfoHandler.SetFpsClickAction(fpsChartWindow.Toggle, () =>
            {
                configuration.FpsLimitEnabled = !configuration.FpsLimitEnabled;
                configuration.Save();
                Toasts.Show("FPS limit", configuration.FpsLimitEnabled
                    ? $"{configuration.FpsLimitTarget} FPS (Locked)"
                    : "Unlocked", Toasts.ShortSec);
            });

            var titleFont = Own(PluginInterface.UiBuilder.FontAtlas.NewGameFontHandle(new GameFontStyle(GameFontFamily.Axis, 32f)));
            Ui.TitleFont  = Own(PluginInterface.UiBuilder.FontAtlas.NewGameFontHandle(new GameFontStyle(GameFontFamily.Axis, 23f)));
            configWindow = Own(new ConfigWindow(new ConfigWindowContext
            {
                Configuration            = configuration,
                CharacterDb              = characterDb,
                PluginInterface          = PluginInterface,
                ObjectTable              = ObjectTable,
                TitleFont                = titleFont,
                LoginInfoHandler         = loginInfoHandler,
                AccessoryHandler         = accessoryHandler,
                RepairHandler            = repairHandler,
                NoKillHandler            = noKillHandler,
                PhysicsHandler           = physicsHandler,
                AntiAfkHandler           = antiAfkHandler,
                FastMouseClickFixHandler = fastMouseClickFixHandler,
                ReadyCheckHandler        = readyCheckHandler,
                FoodCheckHandler         = foodCheckHandler,
                ClientTweaksHandler      = clientTweaksHandler,
                RenderingHandler         = renderingHandler,
                MediaHandler             = mediaHandler,
                HouseReminderHandler     = houseReminderHandler,
                CombatHitHandler         = combatHitHandler,
                RaiseCleanseOverlay      = raiseCleanseOverlay,
                HideMpBarsHandler        = hideMpBarsHandler,
                ActionFadeHandler        = actionFadeHandler,
                LocationDtrHandler       = locationDtrHandler,
                PvpKillHandler           = pvpKillHandler,
                PatHandler               = patHandler,
                LotteryRunHandler        = lotteryRunHandler,
                CharacterUpdateHandler   = characterUpdateHandler,
                AliasHandler             = aliasHandler,
                AliasEditWindow          = aliasEditWindow,
                WotsitHandler            = wotsitHandler,
                SwitchBusyReason         = switcher.BusyReason,
                OnSwitchCharacter        = switcher.SwitchTo,
                OnGoToBid                = switcher.GoToBid,
                OnClientSettingsChanged  = clientWindow.UpdateTitle,
                OnTestDoorbell           = doorbellHandler.Test,
            }));

            var previewRun       = new PreviewBulkRun();
            var bulkRunPreview   = new BulkRunPreviewWindow(previewRun);
            if (PluginInterface.IsDev)
            {
                processMonitorWindow.SetGallery(BuildGallery(new GalleryParts(loginInfoWindow, fpsChartWindow, aliasEditWindow, lotterySaleWindow,
                    estateQuickAddWindow, apartmentSweepWindow, houseReminderWindow, previewRun, raiseCleanseOverlay, pvpKillHandler, patHandler)));
            }

            Window[] windows =
            [
                configWindow, loginInfoWindow, noKillWindow, charPickerWindow, readyCheckOverlay, raiseCleanseOverlay,
                nearbyWindow, fateListWindow, pingChartWindow, fpsChartWindow, foodCheckOverlay, pvpKillOverlay,
                patOverlay, patWindow,
                notesWindow, notePreviewWindow, wardInfoWindow, lotterySaleWindow, estateQuickAddWindow,
                apartmentSweepWindow, houseReminderWindow, characterFolderWindow, mediaWindow, processMonitorWindow,
                commandListWindow, addressWindow, aliasEditWindow, bulkRunPreview,
            ];
            foreach (var window in windows)
                windowSystem.AddWindow(window);

            RegisterCommands();
            aliasHandler.Start();
            wotsitHandler.Start(WotsitEntries);
            configuration.Saved += CloseWindowsWhenOff; // needs the windows to exist

            // Snapshot before anything draws, so a mid-frame toggle cannot desync the colour stack
            PluginInterface.UiBuilder.Draw += Theme.Sync;
            PluginInterface.UiBuilder.Draw += WarmSettingsForWotsit;
            PluginInterface.UiBuilder.Draw += windowSystem.Draw;
            PluginInterface.UiBuilder.Draw += nearbyWindow.DrawMarkers;
            PluginInterface.UiBuilder.Draw += nearbyMap.Draw;
            PluginInterface.UiBuilder.Draw += nearbySelection.Apply; // after the two above, they say who
            PluginInterface.UiBuilder.Draw += mediaExpBarHandler.DrawOverlay;
            PluginInterface.UiBuilder.Draw += Toasts.Draw;
            PluginInterface.UiBuilder.OpenConfigUi += OpenConfigUi;
            PluginInterface.UiBuilder.OpenMainUi   += OpenMainUi;

            titleMenuIcon = TextureProvider.GetFromManifestResource(Assembly.GetExecutingAssembly(), "HoliestFluffiness.Images.menu_icon.png");
            SyncTitleMenuEntry();
            Framework.Update += OnFrameworkUpdate;

            ClientState.Login  += OnLogin;
            ClientState.Logout += OnLogout;

            AddonLifecycle.RegisterListener(AddonEvent.PostSetup, AddonNames.TitleMenu,           OnCharaSelectForPicker);
            AddonLifecycle.RegisterListener(AddonEvent.PostSetup, AddonNames.CharaSelectListMenu, OnCharaSelectListOpened);

            unsafe
            {
                readyCheckHook = Hooks.TryCreate<InitiateReadyCheckDelegate>(
                    (nint)AgentReadyCheck.MemberFunctionPointers.InitiateReadyCheck,
                    OnReadyCheckInitiated, GameInterop, Log,
                    "ReadyCheck: InitiateReadyCheck hook failed, ready-check overlay disabled.", enable: false);
            }
            SyncReadyCheckHook();
            configuration.Saved += SyncReadyCheckHook;
        }
        catch
        {
            // Dalamud never calls Dispose on a plugin that failed to load, so our threads would keep running
            DisposeOwned();
            throw;
        }
    }

    private void OpenConfigUi() => OpenConfig();
    private void OpenMainUi()   => OpenConfig(ConfigSection.Characters);

    // Toggled live, so the title-screen entry is added and removed to match the setting
    private void SyncTitleMenuEntry()
    {
        bool shouldShow = configuration.CharactersDbEnabled;
        if (shouldShow && titleMenuEntry == null && titleMenuIcon != null)
        {
            titleMenuEntry = TitleScreenMenu.AddEntry("Change Character", titleMenuIcon, OpenMainUi);
        }
        else if (!shouldShow && titleMenuEntry != null)
        {
            TitleScreenMenu.RemoveEntry(titleMenuEntry);
            titleMenuEntry = null;
        }
    }

    private void OnFrameworkUpdate(IFramework fw) => SyncTitleMenuEntry();

    private void OnLogin()  => clientWindow.UpdateTitle();
    private void OnLogout(int type, int code) => clientWindow.OnLogout();

    private void CloseWindowsWhenOff()
    {
        if (!configuration.AddressesEnabled) addressWindow.IsOpen = false;
        if (!configuration.PatAny) patWindow.IsOpen = false;
        if (!configuration.NotesEnabled)
        {
            notesWindow.IsOpen       = false;
            notePreviewWindow.IsOpen = false;
        }
    }

    // The settings list only fills up by drawing the pages, and Wotsit can't wait for someone to open them
    private void WarmSettingsForWotsit()
    {
        if (configuration.WotsitSettingsEnabled && configWindow.WarmSearchIndexHidden())
            wotsitHandler.RequestSync();
    }

    private void OnRequestShowNotePreview(List<NoteRecord> notes) => notePreviewWindow.Show(notes);

    private void OnRequestUpdateDutyPreview(List<NoteRecord> notes, int? dutyId) => notePreviewWindow.UpdateDutyPreview(notes, dutyId);

    private void OnNoKillLobbyError(bool isAuth)
    {
        var (name, world) = (switcher.LastKnownName, switcher.LastKnownWorld);
        // Runs inside the lobby hook, so open UI on the next tick instead
        if (!configuration.NoKillDisablePopup)
        {
            var count = noKillHandler.InterceptCount;
            Framework.RunOnTick(() => noKillWindow.Show(count, name, world, noKillHandler.InterceptLog));
        }
        // Stays synchronous: the CharaSelect dialogue handler reads this target as soon as it appears
        if (!isAuth && !string.IsNullOrEmpty(name) && !string.IsNullOrEmpty(world))
            noKillHandler.SetAutoLoginTarget(name, world);
    }

    private void OnCharaSelectForPicker(AddonEvent type, AddonArgs args)
    {
        if (!configuration.CharacterPickerOnMainMenu) return;
        if (switcher.IsSwitching) return;
        if (noKillHandler.PendingAutoLogin || noKillHandler.IsReconnecting) return;
        if (LifestreamIpc.IsBusy()) return;
        var chars = characterDb.GetAll();
        if (chars.Count == 0) return;
        charPickerWindow.Show(chars);
    }

    // Manual navigation to character select dismisses the picker
    private void OnCharaSelectListOpened(AddonEvent type, AddonArgs args) => charPickerWindow.IsOpen = false;

    private void OnCountdownStarted()
    {
        if (configuration.ClientFlashOnCountdown)
            clientWindow.Flash();
    }

    private void SyncReadyCheckHook() => readyCheckHook.SetEnabled(configuration.NeedsReadyCheck);

    private unsafe void OnReadyCheckInitiated(AgentReadyCheck* self)
    {
        readyCheckHook?.Original(self);
        try
        {
            if (configuration.ClientFlashOnReadyCheck)
                clientWindow.Flash();
            readyCheckHandler.OnBegin();
            foodCheckHandler.OnReadyCheck();
        }
        catch (Exception ex) { Log.Error(ex, "Ready check handler failed."); }
    }

    public void Dispose()
    {
        // Stop everything that can call back into us first
        PluginInterface.UiBuilder.Draw -= Theme.Sync;
        PluginInterface.UiBuilder.Draw -= WarmSettingsForWotsit;
        PluginInterface.UiBuilder.Draw -= windowSystem.Draw;
        PluginInterface.UiBuilder.Draw -= nearbyWindow.DrawMarkers;
        PluginInterface.UiBuilder.Draw -= nearbyMap.Draw;
        PluginInterface.UiBuilder.Draw -= nearbySelection.Apply;
        PluginInterface.UiBuilder.Draw -= mediaExpBarHandler.DrawOverlay;
        PluginInterface.UiBuilder.Draw -= Toasts.Draw;
        PluginInterface.UiBuilder.OpenConfigUi -= OpenConfigUi;
        PluginInterface.UiBuilder.OpenMainUi   -= OpenMainUi;
        Framework.Update   -= OnFrameworkUpdate;
        ClientState.Login  -= OnLogin;
        ClientState.Logout -= OnLogout;
        AddonLifecycle.UnregisterListener(OnCharaSelectForPicker, OnCharaSelectListOpened);
        configuration.Saved -= SyncReadyCheckHook;
        readyCheckHook?.Dispose();
        readyCheckHandler.ReadyCheckEnded  -= foodCheckHandler.Invalidate;
        foodCheckHandler.CountdownStarted  -= OnCountdownStarted;
        noKillHandler.OnLobbyError         -= OnNoKillLobbyError;
        notesHandler.RequestShowPreview       -= OnRequestShowNotePreview;
        notesHandler.RequestUpdateDutyPreview -= OnRequestUpdateDutyPreview;
        configuration.Saved                   -= CloseWindowsWhenOff;
        UnregisterCommands();

        if (titleMenuEntry != null)
        {
            TitleScreenMenu.RemoveEntry(titleMenuEntry);
            titleMenuEntry = null;
        }

        // RemoveAllWindows only unregisters from the draw loop; disposable windows are in `owned`
        windowSystem.RemoveAllWindows();

        DisposeOwned();
    }

    private void DisposeOwned()
    {
        for (var i = owned.Count - 1; i >= 0; i--)
        {
            // One failure must not leave the rest running
            try { owned[i].Dispose(); }
            catch (Exception ex) { Log.Error(ex, "Failed to dispose {Type}", owned[i].GetType().Name); }
        }

        HookRegistry.Clear();
        FeatureFaults.Clear();
        SoundEngine.Shutdown(); // last: handlers above can still queue a sound while disposing
    }
}
