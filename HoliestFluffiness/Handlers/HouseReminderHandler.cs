using System;
using System.Collections.Generic;
using System.Linq;
using Dalamud.Plugin.Services;
using FFXIVClientStructs.FFXIV.Client.Game;

namespace HoliestFluffiness.Handlers;

// LastVisitUtc is null when the plugin has never seen this character enter the current house
public sealed record HouseRisk(CharacterRecord Character, string House, DateTime? LastVisitUtc, double DaysLeft);

// Records every time a character walks into their own private estate, and works out which houses are
// getting close to the game's 45 day auto-demolition. Apartments are left out, they are not demolished.
public sealed class HouseReminderHandler : IDisposable
{
    public const int DemolitionDays = 45;

    private const long PollIntervalMs  = 1000;
    private const long AutoShowDelayMs = 5000;
    private const long ListRefreshMs   = 30_000;

    private readonly Configuration configuration;
    private readonly CharacterDb characterDb;
    private readonly IFramework framework;
    private readonly IClientState clientState;
    private readonly IObjectTable objectTable;
    private readonly ICondition condition;
    private readonly IPluginLog log;

    private long lastPollMs;
    private bool wasInsideOwnHouse;
    private bool loggedUnmatchedHouse;

    // Auto-show runs once per game session, a few seconds after the first login that has a house at risk
    private long autoShowAtMs;
    private bool autoShown;

    private IReadOnlyList<CharacterRecord>? riskSource;
    private int  riskVisitsVersion = -1;
    private int  riskDays = -1;
    private long riskBuiltMs;
    private List<HouseRisk> riskCache = [];

    public bool IsOpen { get; private set; }

    public HouseReminderHandler(Configuration configuration, CharacterDb characterDb, IFramework framework,
        IClientState clientState, IObjectTable objectTable, ICondition condition, IPluginLog log)
    {
        this.configuration = configuration;
        this.characterDb   = characterDb;
        this.framework     = framework;
        this.clientState   = clientState;
        this.objectTable   = objectTable;
        this.condition     = condition;
        this.log           = log;

        framework.Update  += OnFrameworkUpdate;
        clientState.Login += OnLogin;
        if (clientState.IsLoggedIn) OnLogin();
    }

    public void Show() => IsOpen = true;
    public void Close() => IsOpen = false;

    private void OnLogin() => autoShowAtMs = Environment.TickCount64 + AutoShowDelayMs;

    // Houses whose demolition is within the configured number of days, or that have never been visited
    // with the plugin running. Rebuilt on change or every 30s (the days left tick down on their own).
    public IReadOnlyList<HouseRisk> GetAtRisk()
    {
        var all     = characterDb.GetAllCached();
        var version = characterDb.HouseVisitsVersion;
        var days    = configuration.HouseReminderDays;
        var now     = Environment.TickCount64;
        if (ReferenceEquals(all, riskSource) && version == riskVisitsVersion && days == riskDays &&
            now - riskBuiltMs < ListRefreshMs)
            return riskCache;

        var visits = characterDb.GetAllHouseVisits().ToDictionary(v => v.Key);
        var utcNow = DateTime.UtcNow;
        var list   = new List<HouseRisk>();
        foreach (var rec in all)
        {
            var house = rec.PrivateHouse;
            if (string.IsNullOrEmpty(house) || house.EndsWith(" Apartment", StringComparison.Ordinal)) continue;

            DateTime? last = visits.TryGetValue(rec.Key, out var v) && v.House == house ? v.LastVisit : null;
            var daysLeft   = last is { } l ? DemolitionDays - (utcNow - l).TotalDays : double.NegativeInfinity;
            if (last == null || daysLeft <= days)
                list.Add(new HouseRisk(rec, house, last, daysLeft));
        }

        // Most urgent first; never-tracked ones last, since there is nothing to say about them yet
        riskCache = [.. list
            .OrderBy(r => r.LastVisitUtc == null)
            .ThenBy(r => r.DaysLeft)
            .ThenBy(r => r.Character.World)
            .ThenBy(r => r.Character.Name)];
        riskSource        = all;
        riskVisitsVersion = version;
        riskDays          = days;
        riskBuiltMs       = now;
        return riskCache;
    }

    private void OnFrameworkUpdate(IFramework fw)
    {
        var now = Environment.TickCount64;
        if (now - lastPollMs < PollIntervalMs) return;
        lastPollMs = now;

        if (!configuration.CharactersDbEnabled) return;
        if (!Common.TryGetLocalPlayer(objectTable, out var player) || Common.IsBetweenAreas(condition))
        {
            wasInsideOwnHouse = false;
            return;
        }

        try
        {
            TrackVisit(player);
        }
        catch (Exception ex)
        {
            log.Warning(ex, "[HF] House reminder: visit check failed.");
        }

        if (!autoShown && autoShowAtMs != 0 && now >= autoShowAtMs)
        {
            autoShowAtMs = 0;
            if (configuration.HouseReminderEnabled && GetAtRisk().Count > 0)
            {
                autoShown = true;
                IsOpen    = true;
            }
        }
    }

    private unsafe void TrackVisit(Dalamud.Game.ClientState.Objects.SubKinds.IPlayerCharacter player)
    {
        var housing = HousingManager.Instance();
        var inside  = housing != null && housing->IsInside() && player.CurrentWorld.RowId == player.HomeWorld.RowId;
        if (!inside)
        {
            wasInsideOwnHouse = false;
            return;
        }
        if (wasInsideOwnHouse) return;

        var owned = HousingManager.GetOwnedHouseId(EstateType.PersonalEstate);
        var label = LoginInfoHandler.HouseLabel(owned, allowApartment: true);
        if (label == null || owned.IsApartment) return;

        var here = housing->GetCurrentIndoorHouseId();
        // Room is left out on purpose: the basement and other rooms of the same house count too
        if (here.TerritoryTypeId != owned.TerritoryTypeId || here.WardIndex != owned.WardIndex ||
            here.PlotIndex != owned.PlotIndex || here.IsApartment)
        {
            if (!loggedUnmatchedHouse)
            {
                loggedUnmatchedHouse = true;
                log.Debug("[HF] House reminder: inside {Here:X16}, own house is {Owned:X16}, not a match.",
                    here.Id, owned.Id);
            }
            return;
        }

        wasInsideOwnHouse = true;
        var key      = Common.CharacterKey(player);
        var previous = characterDb.GetAllHouseVisits().FirstOrDefault(v => v.Key == key && v.House == label);
        characterDb.SetHouseVisit(key, label, DateTime.UtcNow);
        log.Debug("[HF] House reminder: {Key} entered {House}, demolition timer reset.", key, label);

        if (configuration.HouseReminderEnabled)
            Common.ShowToast("House visit recorded", VisitToastMessage(label, previous?.LastVisit));
    }

    private static string VisitToastMessage(string house, DateTime? previousUtc)
    {
        string last;
        if (previousUtc is not { } prev)
        {
            last = "First visit tracked";
        }
        else
        {
            var daysAgo = (int)Math.Floor((DateTime.UtcNow - prev).TotalDays);
            last = daysAgo <= 0 ? "Last visit: earlier today"
                 : daysAgo == 1 ? "Last visit: 1 day ago"
                 : $"Last visit: {daysAgo} days ago";
        }
        return $"{house}\nDemolition timer reset to {DemolitionDays} days\n{last}";
    }

    public void Dispose()
    {
        framework.Update  -= OnFrameworkUpdate;
        clientState.Login -= OnLogin;
    }
}
