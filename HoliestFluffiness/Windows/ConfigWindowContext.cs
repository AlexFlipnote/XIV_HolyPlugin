using System;
using Dalamud.Interface.ManagedFontAtlas;
using Dalamud.Plugin;
using Dalamud.Plugin.Services;
using HoliestFluffiness.Handlers;

namespace HoliestFluffiness.Windows;

// Everything the settings window reads or drives, handed over in one named block instead of a long
// constructor plus a setter per handler
public sealed class ConfigWindowContext
{
    public required Configuration Configuration { get; init; }
    public required CharacterDb CharacterDb { get; init; }
    public required IDalamudPluginInterface PluginInterface { get; init; }
    public required IObjectTable ObjectTable { get; init; }
    public required IFontHandle TitleFont { get; init; }
    public required LoginInfoHandler LoginInfoHandler { get; init; }
    public required AccessoryHandler AccessoryHandler { get; init; }
    public required RepairHandler RepairHandler { get; init; }
    public required NoKillHandler NoKillHandler { get; init; }
    public required PhysicsHandler PhysicsHandler { get; init; }
    public required AntiAfkHandler AntiAfkHandler { get; init; }
    public required FastMouseClickFixHandler FastMouseClickFixHandler { get; init; }
    public required ReadyCheckHandler ReadyCheckHandler { get; init; }
    public required FoodCheckHandler FoodCheckHandler { get; init; }
    public required ClientTweaksHandler ClientTweaksHandler { get; init; }
    public required RenderingHandler RenderingHandler { get; init; }
    public required MediaHandler MediaHandler { get; init; }
    public required HouseReminderHandler HouseReminderHandler { get; init; }
    public required CombatHitHandler CombatHitHandler { get; init; }
    public required RaiseCleanseOverlay RaiseCleanseOverlay { get; init; }
    public required HideMpBarsHandler HideMpBarsHandler { get; init; }
    public required ActionFadeHandler ActionFadeHandler { get; init; }
    public required LocationDtrHandler LocationDtrHandler { get; init; }
    public required PvpKillHandler PvpKillHandler { get; init; }
    public required PatHandler PatHandler { get; init; }
    public required LotteryRunHandler LotteryRunHandler { get; init; }
    public required CharacterUpdateHandler CharacterUpdateHandler { get; init; }
    public required AliasHandler AliasHandler { get; init; }
    public required AliasEditWindow AliasEditWindow { get; init; }
    public required WotsitHandler WotsitHandler { get; init; }
    // Why a character switch or Lifestream trip can't start right now, or null when it can
    public required Func<string?> SwitchBusyReason { get; init; }
    // Switch to a character by name and world
    public required Action<string, string> OnSwitchCharacter { get; init; }
    // Switch to the bid's character if needed, then travel to the plot
    public required Action<CharacterRecord, HousingBidRecord> OnGoToBid { get; init; }
    // Re-apply the client window title after its settings change
    public required Action OnClientSettingsChanged { get; init; }
    // Preview a doorbell event (0=enter, 1=already-here, 2=leave)
    public required Action<int> OnTestDoorbell { get; init; }
}
