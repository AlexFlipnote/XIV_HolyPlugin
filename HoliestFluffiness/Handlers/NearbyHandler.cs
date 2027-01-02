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

// In drawing order, so whoever is targeting you ends up on top
public enum MapDotKind { Other, Fc, Friend, Targeting }

public readonly record struct MapDot(int ObjectIndex, ulong GameObjectId, MapDotKind Kind);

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

    private readonly Throttle scanThrottle = new(100);


    public Func<bool>? ShouldRun { get; set; }

    public List<NearbyPlayer> NearbyPlayers     { get; private set; } = [];
    public List<Targeter>     CurrentTargeters  { get; private set; } = [];
    public List<Targeter>     PreviousTargeters { get; private set; } = [];
    public List<MapDot>       MapDots           { get; } = [];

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

    // The existing entry keeps its first-seen time; a new targeter starts now
    private Targeter KeepOrCreateTargeter(IPlayerCharacter pc) =>
        CurrentTargeters.FirstOrDefault(c => c.GameObjectId == pc.GameObjectId)
        ?? new Targeter(pc.Name.TextValue, Player.WorldName(pc) ?? "", pc.GameObjectId, DateTime.Now);

    private void OnUpdate(IFramework fw)
    {
        if (ShouldRun?.Invoke() != true) return;
        if (!scanThrottle.Due()) return;

        var local = objectTable.LocalPlayer;
        if (local == null) return;

        if (DetailWanted?.Invoke() == true)
            UpdateNearby(local);
        else
            CountNearby(local);

        MapDots.Clear();
        if (config.NearbyMinimapAny) UpdateMapDots(local);

        if (config.NearbyShowTargeters)
            UpdateTargeters(local);
        else if (CurrentTargeters.Count > 0)
            CurrentTargeters = []; // only on change: the window re-sorts whenever this reference changes
    }

    private bool Counts(IPlayerCharacter pc, IPlayerCharacter local) =>
        pc.GameObjectId != local.GameObjectId && pc.Level != 0 &&
        !(config.NearbyFilterLowLevel && pc.Level <= 3) &&
        !(config.NearbyFilterAfk && Player.IsAfk(pc));

    private void CountNearby(IPlayerCharacter local)
    {
        var count = config.NearbyDebugSelf ? 1 : 0;
        // Indexes 0-199 only: real players. Client objects above that are local copies (GPose, cutscenes).
        foreach (var obj in objectTable.CharacterManagerObjects)
            if (obj is IPlayerCharacter pc && Counts(pc, local)) count++;
        NearbyCount = count;
    }

    // Only who to draw. Where they are is read every frame by the overlay, or the dots would stutter.
    private unsafe void UpdateMapDots(IPlayerCharacter local)
    {
        var localFcTag = ((Character*)local.Address)->FreeCompanyTag;
        var hasFc      = localFcTag[0] != 0;

        foreach (var obj in objectTable.CharacterManagerObjects)
        {
            if (obj is not IPlayerCharacter pc || !Counts(pc, local)) continue;
            var chara = (Character*)pc.Address;
            if (chara->IsPartyMember || chara->IsAllianceMember) continue; // the game already shows them

            AddMapDot(pc, chara->IsFriend, hasFc && localFcTag.SequenceEqual(chara->FreeCompanyTag),
                pc.TargetObjectId == local.GameObjectId);
        }

        if (config.NearbyDebugSelf)
            AddMapDot(local, config.NearbyDebugSelfAs == 1, config.NearbyDebugSelfAs == 2, config.NearbyDebugSelfAs == 4);

        MapDots.Sort((a, b) => a.Kind.CompareTo(b.Kind));
    }

    // A friend in the same FC still shows when only one of the two is ticked
    private void AddMapDot(IPlayerCharacter pc, bool isFriend, bool isFc, bool isTargeting)
    {
        MapDotKind? kind =
            isTargeting && config.NearbyMinimapTargeting        ? MapDotKind.Targeting :
            isFriend && config.NearbyMinimapFriends             ? MapDotKind.Friend :
            isFc && config.NearbyMinimapFc                      ? MapDotKind.Fc :
            !isFriend && !isFc && config.NearbyMinimapOthers    ? MapDotKind.Other : null;
        if (kind is { } k) MapDots.Add(new MapDot(pc.ObjectIndex, pc.GameObjectId, k));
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

        foreach (var obj in objectTable.CharacterManagerObjects)
        {
            if (obj is not IPlayerCharacter pc) continue;
            if (!Counts(pc, local)) continue;

            var chara    = (Character*)pc.Address;
            var isFriend = chara->IsFriend;
            var fcTag    = pc.CompanyTag.TextValue;
            var isLocalFc = !string.IsNullOrEmpty(localFcTag) && fcTag == localFcTag;

            players.Add(new NearbyPlayer(
                pc.Name.TextValue,
                Player.WorldName(pc) ?? "",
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
                Player.WorldName(local) ?? "",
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
            newCurrent.Add(KeepOrCreateTargeter(local));
        }

        if (config.NearbyTargeterTrackSelf && targetManager.Target?.GameObjectId == local.GameObjectId)
        {
            newCurrent.Add(KeepOrCreateTargeter(local));
        }

        foreach (var obj in objectTable.CharacterManagerObjects)
        {
            if (obj is not IPlayerCharacter pc) continue;
            if (pc.GameObjectId == local.GameObjectId) continue;
            if (pc.TargetObjectId != local.GameObjectId) continue;

            newCurrent.Add(KeepOrCreateTargeter(pc));
        }

        // One sound per new targeter; ShouldRun already keeps this out of PvP
        if (config.NearbyTargeterSound)
            foreach (var _ in newCurrent.Where(n => CurrentTargeters.All(c => c.GameObjectId != n.GameObjectId)))
                SoundEngine.PlayConfigured(config.NearbyTargeterSoundPath, SoundPaths.Targeted, config.NearbyTargeterSoundVolume);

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
