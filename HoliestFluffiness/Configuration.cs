using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using System.Runtime.Serialization;
using Dalamud.Configuration;
using Dalamud.Plugin;

namespace HoliestFluffiness;

public enum LoginInfoDisplay { Echo = 0, Popup = 1, Toast = 2 }
public enum PingDisplay { Last = 0, Average = 1, Both = 2 }
public enum MediaBarSlot { TopLeft = 0, TopRight = 1, BottomLeft = 2, BottomRight = 3 }
public enum DisableRenderMode { Unfocused = 0, Always = 1 }

[Serializable]
public class Configuration : IPluginConfiguration
{
    // Exposed so Social.cs's "Set to default" button can reuse them
    public static readonly Vector4 DefaultNearbyColParty   = new(100/255f, 180/255f, 255/255f, 1f);
    public static readonly Vector4 DefaultNearbyColFriend  = new(1f, 127/255f, 0f, 1f);
    public static readonly Vector4 DefaultNearbyColLocalFc = new(220/255f, 200/255f, 80/255f, 1f);
    public static readonly Vector4 DefaultNearbyColOther     = Theme.ColBlue;
    public static readonly Vector4 DefaultNearbyColHighlight = new(1f, 80/255f, 200/255f, 1f);
    public static readonly Vector4 DefaultNearbyColTargeting = new(1f, 50/255f, 50/255f, 1f); // ColOrange looks just like a friend on the map
    public const int DefaultNearbyDotSize = 5;
    // RezPls defaults
    public static readonly Vector4 DefaultRaiseColRaised    = new(0f, 1f, 210/255f, 1f);
    public static readonly Vector4 DefaultRaiseColRaising   = new(0f, 1f, 0f, 1f);
    public static readonly Vector4 DefaultRaiseColRedundant = new(1f, 0f, 0f, 1f);
    public static readonly Vector4 DefaultRaiseColCleanse   = new(202/255f, 0f, 1f, 1f);

    public int Version { get; set; } = 2;

    // Unlocked from the About page
    public bool  ThemeDisableCustom { get; set; } = false;
    public float ThemeOpacity       { get; set; } = 1f;

    public bool AccessoryEnabled { get; set; } = false;
    public int AccessoryInventory { get; set; } = 0;
    public int AccessoryInventoryMin { get; set; } = 0;
    public string AccessoryName { get; set; } = "Angel Wings";
    public List<string> AccessoryWhitelist { get; set; } = [];
    public bool ShowCharacterInfo { get; set; } = false;
    public bool InfoEnabled { get; set; } = false;
    public bool AdventurePlateEnabled { get; set; } = false;
    public bool ShowPrivateHouseLocation { get; set; } = false;
    public bool ShowFcHouseLocation { get; set; } = false;
    public LoginInfoDisplay LoginInfoDisplay { get; set; } = LoginInfoDisplay.Echo;
    // Order of the 5 info items: 0=Character, 1=SearchInfo, 2=PrivateHouse, 3=FreeCompany, 4=FcHouse
    public List<int> LoginInfoOrder { get; set; } = [0, 1, 2, 3, 4];
    public bool CharactersDbEnabled { get; set; } = false;
    public bool CharactersDbShortenNumbers { get; set; } = false;
    public int CharactersDbStaleDays { get; set; } = 7;
    public bool FcPointsTrackingEnabled { get; set; } = false;
    public bool AddressesEnabled { get; set; } = false;
    public bool BidsEnabled { get; set; } = false;
    public bool AddressQuickAddEnabled { get; set; } = false;
    public bool HouseReminderEnabled { get; set; } = false;
    public int  HouseReminderDays    { get; set; } = 5;
    public bool   LotteryBidSound       { get; set; } = false;
    public string LotteryBidSoundPath   { get; set; } = "";
    public float  LotteryBidSoundVolume { get; set; } = 0.5f;
    public bool   LotteryWinSound       { get; set; } = false;
    public string LotteryWinSoundPath   { get; set; } = "";
    public float  LotteryWinSoundVolume { get; set; } = 0.5f;
    public bool CharacterFolderCopyEnabled { get; set; } = false;
    public int LastSelectedSection { get; set; } = 0;

    public bool ServerInfoPingEnabled { get; set; } = false;
    public PingDisplay ServerInfoPingDisplay { get; set; } = PingDisplay.Last;
    public bool ServerInfoFpsEnabled { get; set; } = false;
    public bool ServerInfoFpsLive    { get; set; } = false;
    public bool FpsLimitEnabled      { get; set; } = false;
    public int  FpsLimitTarget       { get; set; } = 60;
    public bool FpsLimitBackgroundEnabled { get; set; } = false;
    public int  FpsLimitBackgroundTarget  { get; set; } = 15;
    public bool FpsLimitAfkEnabled        { get; set; } = false;
    public int  FpsLimitAfkTarget         { get; set; } = 15;

    public bool RepairLowEnabled { get; set; } = false;
    public float RepairLowThreshold { get; set; } = 50f;
    public bool RepairCriticalEnabled { get; set; } = false;
    public float RepairCriticalThreshold { get; set; } = 25f;

    public bool AlwaysYesEnabled { get; set; } = false;
    public bool AltF4ExitEnabled { get; set; } = false;
    public string ClientTitlePrefix { get; set; } = "";
    public bool ClientAppendNameOnLogin { get; set; } = false;
    public bool ClientFlashOnTell      { get; set; } = false;
    public bool ClientFlashOnReadyCheck { get; set; } = false;
    public bool ClientFlashOnAlarm     { get; set; } = false;
    public bool ClientFlashOnCombat    { get; set; } = false;
    public bool ClientFlashOnCountdown { get; set; } = false;
    public bool TitleMovieDisabled { get; set; } = false;
    public bool HotbarLockHidden { get; set; } = false;
    public bool FastMouseClickFixEnabled { get; set; } = false;
    public bool DrawSheatheEmoteEnabled { get; set; } = false;
    public bool SkipFadeEnabled { get; set; } = false;
    public bool DisableRenderEnabled { get; set; } = false;
    public DisableRenderMode DisableRenderMode { get; set; } = DisableRenderMode.Unfocused;
    public bool DisableRenderForce { get; set; } = false;
    public bool CharacterPickerOnMainMenu { get; set; } = false;

    // "<song>", "<artist>", "<app>" and "<time>" are filled in for the server info bar entry
    public const string DefaultMediaDtrFormat = "<song>";
    public bool   MediaEnabled       { get; set; } = false;
    public bool   MediaExpBarEnabled { get; set; } = false;
    // What the experience bar shows, and in which corner around the bar
    public bool         MediaBarShowSong     { get; set; } = false;
    public MediaBarSlot MediaBarSongSlot     { get; set; } = MediaBarSlot.TopLeft;
    public bool         MediaBarShowTime     { get; set; } = false;
    public MediaBarSlot MediaBarTimeSlot     { get; set; } = MediaBarSlot.TopRight;
    public bool         MediaBarShowVolume   { get; set; } = false;
    public MediaBarSlot MediaBarVolumeSlot   { get; set; } = MediaBarSlot.BottomLeft;
    public bool         MediaBarShowControls { get; set; } = false;
    public MediaBarSlot MediaBarControlsSlot { get; set; } = MediaBarSlot.BottomRight;
    // The game's own job/level/EXP line keeps its spot under the bar unless hidden, so this one starts on
    public bool         MediaBarShowJob      { get; set; } = true;
    public bool   MediaDtrEnabled    { get; set; } = false;
    public string MediaDtrFormat     { get; set; } = DefaultMediaDtrFormat;

    // Tags are listed in LocationInfo.Tags; empty and repeated tags drop out with their separator
    public const string DefaultLocationDtrFormat = "<area>, <zone> <ward> <instance>";
    public bool   LocationDtrEnabled { get; set; } = false;
    public string LocationDtrFormat  { get; set; } = DefaultLocationDtrFormat;
    // Same tags; a typed \n starts a new line
    public const string DefaultLocationDtrTooltipFormat = @"<subarea>\n<area>\n<zone> <instance>\n<region>\n<ward>, <plot>";
    public string LocationDtrTooltipFormat { get; set; } = DefaultLocationDtrTooltipFormat;

    public bool NoKillEnabled { get; set; } = false;
    public bool NoKillDisablePopup { get; set; } = false;

    public bool PhysicsEnabled { get; set; } = false;
    public float PhysicsTargetFps { get; set; } = 60f;

    public bool AntiAfkEnabled { get; set; } = false;
    public int AntiAfkTimerLimit { get; set; } = 30;
    public bool AntiAfkRespectManualAfk { get; set; } = false;

    public bool DutyTimerEnabled       { get; set; } = false;
    public bool QueueTimerEnabled      { get; set; } = false;
    public bool CastBarAetheryteEnabled { get; set; } = false;

    public bool  LootFadeEnabled { get; set; } = false;
    public float LootFadePercent { get; set; } = 0.5f;

    public bool  ActionFadeEnabled   { get; set; } = false;
    public float ActionFadePercent   { get; set; } = 0.7f;
    public bool HideMpBarsPartyList   { get; set; } = false;
    public bool HideMpBarsParamWidget { get; set; } = false;

    public bool ReadyCheckShowNames { get; set; } = false;
    public bool ReadyCheckDrawOverlay { get; set; } = false;
    public int ReadyCheckClearAfterSeconds { get; set; } = 10;

    public bool RaiseIndicatorEnabled   { get; set; } = false;
    public bool CleanseIndicatorEnabled { get; set; } = false;
    public bool RaiseCleanseOwnJobOnly  { get; set; } = false;
    public Vector4 RaiseColRaised       { get; set; } = DefaultRaiseColRaised;
    public Vector4 RaiseColRaising      { get; set; } = DefaultRaiseColRaising;
    public Vector4 RaiseColRedundant    { get; set; } = DefaultRaiseColRedundant;
    public Vector4 RaiseColCleanse      { get; set; } = DefaultRaiseColCleanse;

    public bool WardInfoWindowEnabled { get; set; } = false;

    // Copies the sale one-liner when a "For Sale" placard opens. Opt-in, it overwrites the clipboard.
    public bool LotteryAutoCopy { get; set; } = false;

    // Clicking an unowned plot in /wardinfo also walks to and opens its placard on arrival
    public bool WardInfoOpenPlacard { get; set; } = false;

    // Districts "Sweep all districts" walks
    public bool WardInfoAutoSweepMist          { get; set; } = false;
    public bool WardInfoAutoSweepLavenderBeds  { get; set; } = false;
    public bool WardInfoAutoSweepGoblet        { get; set; } = false;
    public bool WardInfoAutoSweepShirogane     { get; set; } = false;
    public bool WardInfoAutoSweepEmpyreum      { get; set; } = false;

    // "Find apartment" plays this when it reaches a building with a vacant room.
    public bool   WardInfoApartmentSound        { get; set; } = false;
    public string WardInfoApartmentSoundPath    { get; set; } = "";
    public float  WardInfoApartmentSoundVolume  { get; set; } = 0.5f;

    public bool    NearbyDtrEnabled          { get; set; } = false;
    public bool    NearbyShowTargeters       { get; set; } = false;
    public bool    NearbyTargeterTrackSelf   { get; set; } = false;
    public bool    NearbyHideInCombat        { get; set; } = false;
    public bool    NearbyHideInDuty          { get; set; } = false;
    public bool    NearbyFilterAfk           { get; set; } = false;
    public bool    NearbyFilterLowLevel      { get; set; } = false;
    public bool    NearbyDebugSelf           { get; set; } = false;
    public int     NearbyDebugSelfAs         { get; set; } = 0; // 0=Normal 1=Friend 2=FC 3=Party 4=TargetingYou
    public Vector4 NearbyColParty            { get; set; } = DefaultNearbyColParty;
    public Vector4 NearbyColFriend           { get; set; } = DefaultNearbyColFriend;
    public Vector4 NearbyColLocalFc          { get; set; } = DefaultNearbyColLocalFc;
    public bool    NearbyColorJobs           { get; set; } = false;
    public bool    NearbyMarkTargeting        { get; set; } = false;
    public Vector4 NearbyMarkTargetingColour { get; set; } = Theme.ColOrange;
    public int     NearbyMarkTargetingSize   { get; set; } = 5;
    public bool    NearbyTargeterSound       { get; set; } = false;
    public string  NearbyTargeterSoundPath   { get; set; } = "";
    public float   NearbyTargeterSoundVolume { get; set; } = 0.5f;

    // Dots on the minimap. Friends and FC use the nearby colours above, party is skipped as the game shows them
    public bool    NearbyMinimapFriends      { get; set; } = false;
    public bool    NearbyMinimapFc           { get; set; } = false;
    public bool    NearbyMinimapOthers       { get; set; } = false;
    public bool    NearbyMinimapTargeting    { get; set; } = false;
    public bool    NearbyBigMapEnabled       { get; set; } = false; // the same dots on the big map too
    public bool    NearbyMinimapHideInCombat { get; set; } = false;
    public int     NearbyMinimapDotSize      { get; set; } = DefaultNearbyDotSize; // from before every group had its own, still used for the unset ones
    public int?    NearbyMapSizeFriend       { get; set; }
    public int?    NearbyMapSizeFc           { get; set; }
    public int?    NearbyMapSizeOther        { get; set; }
    public int?    NearbyMapSizeTargeting    { get; set; }
    public int?    NearbyMapSizeHighlight    { get; set; }
    public Vector4 NearbyMinimapColOther     { get; set; } = DefaultNearbyColOther;
    public Vector4 NearbyMapColTargeting     { get; set; } = DefaultNearbyColTargeting;
    public Vector4 NearbyMapColHighlight     { get; set; } = DefaultNearbyColHighlight; // hovered or locked
    internal bool  NearbyMinimapAny => NearbyMinimapFriends || NearbyMinimapFc || NearbyMinimapOthers || NearbyMinimapTargeting;

    public bool   CommendationEnabled           { get; set; } = false;
    public string CommendationOneThirdPath      { get; set; } = "";
    public float  CommendationOneThirdVolume    { get; set; } = 0.5f;
    public string CommendationTwoThirdsPath     { get; set; } = "";
    public float  CommendationTwoThirdsVolume   { get; set; } = 0.5f;
    public string CommendationThreeThirdsPath   { get; set; } = "";
    public float  CommendationThreeThirdsVolume { get; set; } = 0.5f;
    public string CommendationAllSevenPath      { get; set; } = "";
    public float  CommendationAllSevenVolume    { get; set; } = 0.5f;

    public bool   DoorbellEnterChat          { get; set; } = false;
    public bool   DoorbellEnterSound         { get; set; } = false;
    public string DoorbellEnterSoundPath     { get; set; } = "";
    public float  DoorbellEnterSoundVolume   { get; set; } = 0.5f;
    public bool   DoorbellLeaveChat          { get; set; } = false;
    public bool   DoorbellLeaveSound         { get; set; } = false;
    public string DoorbellLeaveSoundPath     { get; set; } = "";
    public float  DoorbellLeaveSoundVolume   { get; set; } = 0.5f;
    public bool   DoorbellAlreadyHereChat    { get; set; } = false;
    public bool   DoorbellAlreadyHereSound   { get; set; } = false;
    public string DoorbellAlreadyHereSoundPath   { get; set; } = "";
    public float  DoorbellAlreadyHereSoundVolume { get; set; } = 0.5f;

    // "<player>" becomes a clickable player link when printed
    public const string DefaultDoorbellEnterText       = "<player> has come inside.";
    public const string DefaultDoorbellLeaveText       = "<player> has left the house.";
    public const string DefaultDoorbellAlreadyHereText = "<player> was here when you arrived.";
    public string DoorbellEnterText       { get; set; } = DefaultDoorbellEnterText;
    public string DoorbellLeaveText       { get; set; } = DefaultDoorbellLeaveText;
    public string DoorbellAlreadyHereText { get; set; } = DefaultDoorbellAlreadyHereText;

    // /hdebug view options
    public bool  HdebugHideIdlePlugins { get; set; } = false;
    public bool  HdebugHideSelf        { get; set; } = false;
    public bool  HdebugHideIdleThreads { get; set; } = false;
    public float HdebugSpikeThresholdMs { get; set; } = 25f;
    public bool  HdebugIgnoreLoading   { get; set; } = false;
    // Sources tab: which sections are expanded (all collapsed by default)
    public bool  HdebugSrcOfficialOpen   { get; set; } = false;
    public bool  HdebugSrcThirdPartyOpen { get; set; } = false;
    public bool  HdebugSrcDevOpen        { get; set; } = false;
    public bool  HdebugSrcDuplicatesOpen { get; set; } = false;
    public bool  HdebugSrcUnusedReposOpen { get; set; } = false;
    public bool  HdebugSrcOverlapOpen     { get; set; } = false;
    public bool  HdebugSrcOverlapInstalledOnly { get; set; } = false;

    public bool DynamicTravelerEnabled    { get; set; } = false;
    public bool BlacklistContextMenuEnabled { get; set; } = false;

    public bool LoginSkipLogo    { get; set; } = false;
    public bool PreloadTerritory { get; set; } = false;

    public bool   FoodCheckEcho         { get; set; } = false;
    public bool   FoodCheckHighlight    { get; set; } = false;
    public bool   FoodCheckSound        { get; set; } = false;
    public string FoodCheckSoundPath    { get; set; } = "";
    public float  FoodCheckSoundVolume  { get; set; } = 0.5f;
    public int    FoodCheckThreshold    { get; set; } = 15;
    public bool FoodCheckScopeHighEnd  { get; set; } = false;
    public bool FoodCheckScopeSavage   { get; set; } = false;
    public bool FoodCheckScopeExtreme  { get; set; } = false;
    public bool FoodCheckScopeAny      { get; set; } = false;

    // DC - Direct Critical Damage
    public bool   CombatDcEnabled   { get; set; } = false;
    public string CombatDcSound     { get; set; } = "";
    public float  CombatDcVol       { get; set; } = 0.5f;
    public bool   CombatDcShowText  { get; set; } = false;
    public const string DefaultCombatDcText = "DIRECT CRITICAL HIT!";
    public string CombatDcText      { get; set; } = DefaultCombatDcText;
    // D - Direct Damage
    public bool   CombatDEnabled    { get; set; } = false;
    public string CombatDSound      { get; set; } = "";
    public float  CombatDVol        { get; set; } = 0.5f;
    public bool   CombatDShowText   { get; set; } = false;
    public const string DefaultCombatDText = "Mini crit!";
    public string CombatDText       { get; set; } = DefaultCombatDText;
    // C - Critical Damage
    public bool   CombatCEnabled    { get; set; } = false;
    public string CombatCSound      { get; set; } = "";
    public float  CombatCVol        { get; set; } = 0.5f;
    public bool   CombatCShowText   { get; set; } = false;
    public const string DefaultCombatCText = "CRITICAL HIT!";
    public string CombatCText       { get; set; } = DefaultCombatCText;
    // CHO - Critical Heal (own + own fairy)
    public bool   CombatChoEnabled  { get; set; } = false;
    public string CombatChoSound    { get; set; } = "";
    public float  CombatChoVol      { get; set; } = 0.5f;
    public bool   CombatChoShowText { get; set; } = false;
    public const string DefaultCombatChoText = "CRITICAL HEAL!";
    public string CombatChoText     { get; set; } = DefaultCombatChoText;
    // CHT - Critical Heal (others + their fairies)
    public bool   CombatChtEnabled  { get; set; } = false;
    public string CombatChtSound    { get; set; } = "";
    public float  CombatChtVol      { get; set; } = 0.5f;
    public bool   CombatChtShowText { get; set; } = false;
    public const string DefaultCombatChtText = "THANK YOUR HEALER!";
    public string CombatChtText     { get; set; } = DefaultCombatChtText;

    // PvP multikill announcer
    public bool  PvpKillEnabled       { get; set; } = false;
    // Per-callout on/off by callout id; a missing id uses the callout's default
    public Dictionary<string, bool> PvpKillCallouts { get; set; } = new();
    public bool  PvpKillSound         { get; set; } = false;
    public bool  PvpKillShowText      { get; set; } = false;
    public float PvpKillVolume        { get; set; } = 0.5f;
    public int   PvpKillWindowSeconds { get; set; } = 10;
    public float PvpKillTextScale     { get; set; } = DefaultPvpKillTextScale;
    public float PvpKillTextHeight    { get; set; } = DefaultPvpKillTextHeight;
    public const float DefaultPvpKillTextScale  = 1f;
    public const float DefaultPvpKillTextHeight = 0.25f;

    // Pats, dotes and hugs from other players
    public bool  PatTrackPats          { get; set; } = false;
    public bool  PatTrackDotes         { get; set; } = false;
    public bool  PatTrackHugs          { get; set; } = false;
    public bool  PatFlyText            { get; set; } = false;
    public bool  PatFlyTextNames       { get; set; } = false;
    public bool  PatMilestoneToast     { get; set; } = false;
    public bool  PatMilestoneText      { get; set; } = false;
    public bool  PatComboShow          { get; set; } = false;
    public bool  PatComboSound         { get; set; } = false;
    public float PatComboVolume        { get; set; } = 0.5f;
    public int   PatComboWindowSeconds { get; set; } = 4;
    public bool  PatFeedShow           { get; set; } = false; // "+1 Name" lines next to the combo
    public bool  PatTotalShow          { get; set; } = false; // lifetime total under the combo
    // The ones you give, over their head
    public bool  PatGivenShow          { get; set; } = false; // the combo
    public bool  PatGivenTotal         { get; set; } = false;
    public bool  PatGivenFlyText       { get; set; } = false;
    public bool  PatGivenSound         { get; set; } = false;
    public float PatGivenScale         { get; set; } = DefaultPatGivenScale;
    public float PatTextScale          { get; set; } = DefaultPatTextScale; // the combo, the other two have their own
    public float PatSplashScale        { get; set; } = DefaultPatSplashScale;
    public float PatFeedScale          { get; set; } = DefaultPatFeedScale;
    public float PatTextHeight         { get; set; } = DefaultPatTextHeight;
    public const float DefaultPatTextScale   = 1f;
    public const float DefaultPatSplashScale = 1f;
    public const float DefaultPatGivenScale  = 0.6f;
    public const float DefaultPatFeedScale   = 1f;
    public const float DefaultPatTextHeight  = 0.3f;
    internal bool FoodCheckAny  => FoodCheckEcho || FoodCheckHighlight || FoodCheckSound;
    internal bool ReadyCheckAny => ReadyCheckShowNames || ReadyCheckDrawOverlay;
    // These two hooks serve more than one feature each
    internal bool NeedsCountdown  => FoodCheckAny || ClientFlashOnCountdown;
    internal bool NeedsReadyCheck => FoodCheckAny || ReadyCheckAny || ClientFlashOnReadyCheck;

    internal bool PatAny      => PatTrackPats || PatTrackDotes || PatTrackHugs;
    internal bool PatComboAny => PatComboShow || PatComboSound;
    internal bool PatGivenCombo => PatGivenShow || PatGivenSound;
    internal bool PatGivenAny => PatGivenCombo || PatGivenTotal || PatGivenFlyText;

    // Tables (by table id) whose columns keep fitting their content until the user drags one
    public HashSet<string> AutoWidthTables { get; set; } = [];

    public bool NotesEnabled { get; set; } = false;

    // What the Wotsit plugin's search can find
    public bool WotsitCommandsEnabled { get; set; } = false;
    public bool WotsitSettingsEnabled { get; set; } = false;

    public bool AliasesEnabled { get; set; } = false;
    public List<CommandAlias> CommandAliases { get; set; } = [];

    private IDalamudPluginInterface pluginInterface = null!;

    // These used to be on by default, and an older save may not have them in it. Without this they'd
    // quietly switch off for people already using them
    [OnDeserializing]
    private void KeepOldDefaults(StreamingContext _)
    {
        BidsEnabled = true;
        MediaBarShowSong = true;
        MediaBarShowTime = true;
        MediaBarShowVolume = true;
        MediaBarShowControls = true;
        WardInfoAutoSweepMist = true;
        WardInfoAutoSweepLavenderBeds = true;
        WardInfoAutoSweepGoblet = true;
        WardInfoAutoSweepShirogane = true;
        WardInfoAutoSweepEmpyreum = true;
        HdebugHideIdleThreads = true;
        HdebugIgnoreLoading = true;
        HdebugSrcOverlapInstalledOnly = true;
        PvpKillSound = true;
        PvpKillShowText = true;
    }

    // Notes had no toggle before version 2, so keep them on for anyone who wrote some
    public void Migrate(bool hasNotes)
    {
        if (Version >= 2) return;
        NotesEnabled = hasNotes;
        Version      = 2;
        Save();
    }

    public void Initialize(IDalamudPluginInterface pi)
    {
        pluginInterface = pi;

        // Covers upgrades from old saves
        var expected = Enumerable.Range(0, 5).ToList();
        if (LoginInfoOrder.Count != 5 || !expected.All(LoginInfoOrder.Contains))
            LoginInfoOrder = expected;
    }

    // Every settings change goes through Save, so hook-owning handlers resync from here
    public event Action? Saved;

    public void Save()
    {
        pluginInterface.SavePluginConfig(this);
        Saved?.Invoke();
    }
}
