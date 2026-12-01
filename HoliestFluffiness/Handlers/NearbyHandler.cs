using System;
using System.Collections.Generic;
using System.Linq;
using Dalamud.Game.ClientState.Objects.SubKinds;
using Dalamud.Plugin.Services;
using FFXIVClientStructs.FFXIV.Client.Game.Character;

namespace HoliestFluffiness.Handlers;

public sealed record NearbyPlayer(
    string Name,
    string HomeWorld,
    string CompanyTag,
    string JobAbbr,
    byte   Level,
    bool   IsParty,
    bool   IsFriend,
    bool   IsLocalFc,
    ulong  GameObjectId
);

public sealed record Targeter(
    string   Name,
    string   HomeWorld,
    ulong    GameObjectId,
    DateTime When
);

public sealed class NearbyHandler : IDisposable
{
    private readonly Configuration  config;
    private readonly IObjectTable   objectTable;
    private readonly IFramework     framework;
    private readonly IPartyList     partyList;
    private readonly ITargetManager targetManager;

    private DateTime lastUpdate = DateTime.MinValue;


    public Func<bool>? ShouldRun { get; set; }

    public List<NearbyPlayer> NearbyPlayers     { get; private set; } = [];
    public List<Targeter>     CurrentTargeters  { get; private set; } = [];
    public List<Targeter>     PreviousTargeters { get; private set; } = [];

    public NearbyHandler(Configuration config, IObjectTable objectTable, IFramework framework, IPartyList partyList, ITargetManager targetManager)
    {
        this.config        = config;
        this.objectTable   = objectTable;
        this.framework     = framework;
        this.partyList     = partyList;
        this.targetManager = targetManager;
        framework.Update += OnUpdate;
    }

    public void Dispose() => framework.Update -= OnUpdate;

    public void ClearTargeterHistory() => PreviousTargeters.Clear();

    // True while something needs the full player list (the Nearby window). Otherwise only the server
    // bar's count is wanted, and that skips the per-player records, strings and sort entirely.
    public Func<bool>? DetailWanted { get; set; }

    // Matches NearbyPlayers.Count when the list is built, but is kept current even when it is not
    public int NearbyCount { get; private set; }

    private readonly HashSet<uint>            partyIds    = [];
    private readonly Dictionary<uint, string> jobAbbrevs  = [];

    private void OnUpdate(IFramework fw)
    {
        if (ShouldRun?.Invoke() != true) return;
        if (DateTime.Now - lastUpdate < TimeSpan.FromMilliseconds(100)) return;
        lastUpdate = DateTime.Now;

        var local = objectTable.LocalPlayer;
        if (local == null) return;

        if (DetailWanted?.Invoke() == true)
            UpdateNearby(local);
        else
            CountNearby(local);

        if (config.NearbyShowTargeters)
            UpdateTargeters(local);
        else if (CurrentTargeters.Count > 0)
            CurrentTargeters = []; // only on change: the window re-sorts whenever this reference changes
    }

    private bool Counts(IPlayerCharacter pc, IPlayerCharacter local) =>
        pc.GameObjectId != local.GameObjectId && pc.ObjectIndex < 240 && pc.Level != 0 &&
        !(config.NearbyFilterLowLevel && pc.Level <= 3) &&
        !(config.NearbyFilterAfk && Common.IsAfk(pc));

    private void CountNearby(IPlayerCharacter local)
    {
        var count = config.NearbyDebugSelf ? 1 : 0;
        foreach (var obj in objectTable)
            if (obj is IPlayerCharacter pc && Counts(pc, local)) count++;
        NearbyCount = count;
    }

    private string JobAbbrev(IPlayerCharacter pc)
    {
        var id = pc.ClassJob.RowId;
        if (jobAbbrevs.TryGetValue(id, out var abbrev)) return abbrev;
        abbrev = pc.ClassJob.ValueNullable?.Abbreviation.ExtractText() ?? "?";
        jobAbbrevs[id] = abbrev;
        return abbrev;
    }

    private unsafe void UpdateNearby(IPlayerCharacter local)
    {
        partyIds.Clear();
        foreach (var m in partyList) partyIds.Add(m.EntityId);
        var localFcTag = local.CompanyTag.TextValue;
        var players   = new List<NearbyPlayer>();

        foreach (var obj in objectTable)
        {
            if (obj is not IPlayerCharacter pc) continue;
            if (!Counts(pc, local)) continue;

            var chara    = (Character*)pc.Address;
            var isFriend = chara->IsFriend;
            var fcTag    = pc.CompanyTag.TextValue;
            var isLocalFc = !string.IsNullOrEmpty(localFcTag) && fcTag == localFcTag;

            players.Add(new NearbyPlayer(
                pc.Name.TextValue,
                Common.WorldName(pc) ?? "",
                fcTag,
                JobAbbrev(pc),
                pc.Level,
                partyIds.Contains(pc.EntityId),
                isFriend,
                isLocalFc,
                pc.GameObjectId
            ));
        }

        if (config.NearbyDebugSelf)
        {
            var isFriend    = config.NearbyDebugSelfAs == 1;
            var isLocalFc   = config.NearbyDebugSelfAs == 2;
            var isParty     = config.NearbyDebugSelfAs == 3;
            players.Add(new NearbyPlayer(
                local.Name.TextValue,
                Common.WorldName(local) ?? "",
                local.CompanyTag.TextValue,
                local.ClassJob.ValueNullable?.Abbreviation.ExtractText() ?? "?",
                local.Level,
                isParty, isFriend, isLocalFc,
                local.GameObjectId
            ));
        }

        // Party first, then friends, then local FC, then rest; alphabetical within each group
        NearbyPlayers = [.. players
            .OrderByDescending(p => p.IsParty ? 4 : p.IsFriend ? 3 : p.IsLocalFc ? 2 : 0)
            .ThenBy(p => p.Name)];
        NearbyCount = NearbyPlayers.Count;
    }

    private void UpdateTargeters(IPlayerCharacter local)
    {
        var newCurrent = new List<Targeter>();

        if (config.NearbyDebugSelf && config.NearbyDebugSelfAs == 4)
        {
            var existing = CurrentTargeters.FirstOrDefault(c => c.GameObjectId == local.GameObjectId);
            newCurrent.Add(existing ?? new Targeter(
                local.Name.TextValue,
                Common.WorldName(local) ?? "",
                local.GameObjectId,
                DateTime.Now
            ));
        }

        if (config.NearbyTargeterTrackSelf && targetManager.Target?.GameObjectId == local.GameObjectId)
        {
            var existing = CurrentTargeters.FirstOrDefault(c => c.GameObjectId == local.GameObjectId);
            newCurrent.Add(existing ?? new Targeter(
                local.Name.TextValue,
                Common.WorldName(local) ?? "",
                local.GameObjectId,
                DateTime.Now
            ));
        }

        foreach (var obj in objectTable)
        {
            if (obj is not IPlayerCharacter pc) continue;
            if (pc.GameObjectId == local.GameObjectId) continue;
            if (pc.TargetObjectId != local.GameObjectId) continue;

            var existing = CurrentTargeters.FirstOrDefault(c => c.GameObjectId == pc.GameObjectId);
            newCurrent.Add(existing ?? new Targeter(
                pc.Name.TextValue,
                Common.WorldName(pc) ?? "",
                pc.GameObjectId,
                DateTime.Now
            ));
        }

        // One sound per new targeter; ShouldRun already keeps this out of PvP
        if (config.NearbyTargeterSound)
            foreach (var _ in newCurrent.Where(n => CurrentTargeters.All(c => c.GameObjectId != n.GameObjectId)))
                SoundEngine.PlayConfigured(config.NearbyTargeterSoundPath, "Sounds/Targeting/looking.mp3", config.NearbyTargeterSoundVolume);

        foreach (var stopped in CurrentTargeters.Where(c => newCurrent.All(n => n.GameObjectId != c.GameObjectId)))
        {
            PreviousTargeters.RemoveAll(p => p.GameObjectId == stopped.GameObjectId);
            PreviousTargeters.Insert(0, stopped);
            if (PreviousTargeters.Count > 50)
                PreviousTargeters.RemoveAt(PreviousTargeters.Count - 1);
        }

        CurrentTargeters = newCurrent;
    }
}
