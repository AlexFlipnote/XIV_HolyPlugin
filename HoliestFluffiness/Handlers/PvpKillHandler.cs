using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using Dalamud.Game.ClientState.Objects.Enums;
using Dalamud.Game.ClientState.Objects.SubKinds;
using Dalamud.Hooking;
using Dalamud.Plugin.Services;
using GameObjectId = FFXIVClientStructs.FFXIV.Client.Game.Object.GameObjectId;
using PacketDispatcher = FFXIVClientStructs.FFXIV.Client.Network.PacketDispatcher;

namespace HoliestFluffiness.Handlers;

// PvP kill announcer, League style. The server's Death actor control (category 6) carries the victim as the actor and
// the killer in p1, and only credits the killing blow. It lands ~2s after the HP hits 0, together with the game's own
// "You defeat X." line, which is locale-dependent, so this reads the packet instead.
//
// The voices are from League of Legends. HoliestFluffiness was created under Riot Games' "Legal Jibber Jabber" policy
// using assets owned by Riot Games. Riot Games does not endorse or sponsor this project.
public sealed unsafe class PvpKillHandler : IDisposable
{
    // Sparkle: 0 for none, 1 to 4 for how much the overlay sparkles around the text
    public sealed record Callout(string Text, string Sound, Vector4 Color, int Sparkle = 0)
    {
        // Stable settings key, taken from the sound file name (kill, double_kill, ...)
        public string Id => System.IO.Path.GetFileNameWithoutExtension(Sound);
    }

    private static readonly Vector4 White  = Theme.CalloutWhite;
    private static readonly Vector4 Purple = Theme.CalloutPurple;
    private static readonly Vector4 Orange = Theme.CalloutOrange;
    private static readonly Vector4 Gold   = Theme.CalloutGold;

    // Index = kills in the streak window - 1. Like League, nothing past a penta; the spree callouts carry on from there.
    public static readonly Callout[] Multikills =
    [
        new("ENEMY SLAIN",    "Sounds/PvP/kill.ogg",          White),
        new("DOUBLE KILL",    "Sounds/PvP/double_kill.ogg",   White, 1),
        new("TRIPLE KILL",    "Sounds/PvP/triple_kill.ogg",   Theme.ColBlue, 2),
        new("QUADRA KILL",    "Sounds/PvP/quadra_kill.ogg",   Purple, 3),
        new("PENTA KILL",     "Sounds/PvP/penta_kill.ogg",    Orange, 4),
    ];

    // Kills without dying, no time limit. Index = kills - 3; past the end repeats the last, like League.
    public static readonly Callout[] Sprees =
    [
        new("KILLING SPREE",  "Sounds/PvP/killing_spree.ogg", Theme.ColBlue, 1),
        new("RAMPAGE",        "Sounds/PvP/rampage.ogg",       Purple, 1),
        new("UNSTOPPABLE",    "Sounds/PvP/unstoppable.ogg",   Orange, 2),
        new("DOMINATING",     "Sounds/PvP/dominating.ogg",    Orange, 2),
        new("GODLIKE",        "Sounds/PvP/godlike.ogg",       Theme.ColRed, 3),
        new("LEGENDARY",      "Sounds/PvP/legendary.ogg",     Gold, 4),
    ];
    private const int SpreeStart = 3;

    public static readonly Callout Ace        = new("ACE!",        "Sounds/PvP/ace.ogg",           Gold, 4);
    public static readonly Callout Shutdown   = new("SHUT DOWN",   "Sounds/PvP/shutdown.ogg",      Theme.ColRed, 2);
    public static readonly Callout FirstBlood = new("FIRST BLOOD", "Sounds/PvP/first_blood.ogg",   Theme.ColRed, 2);

    public static readonly Callout[] Others = [Ace, Shutdown, FirstBlood];

    // Every callout is on unless turned off, except the plain KILL, which would fire on most kills
    public bool IsOn(Callout c) => config.PvpKillCallouts.TryGetValue(c.Id, out var on) ? on : c != Multikills[0];

    // The settings checkbox saves the configuration itself
    public void SetOn(Callout c, bool on) => config.PvpKillCallouts[c.Id] = on;

    // League gives the fifth kill a longer leash than the others: 30s after a quadra instead of the usual window
    private const int PentaWindowSeconds = 30;

    // Crystalline Conflict teams; Frontline and Rival Wings enemies are never all in view
    private const int AceTeamSize = 5;

    // Callouts of the same kill play one after another, this far apart, so none cuts off the previous
    private const long CalloutGapMs = 1300;
    private const int  MaxQueued    = 3;

    private const uint DeathCategory = 6;

    private readonly Configuration config;
    private readonly IClientState  clientState;
    private readonly IObjectTable  objectTable;
    private readonly IFramework    framework;
    private readonly IPluginLog    log;

    private delegate void ActorControlDelegate(
        uint entityId, uint category, uint p1, uint p2, uint p3, uint p4,
        uint p5, uint p6, uint p7, uint p8, GameObjectId targetId, bool isRecorded);

    private readonly Hook<ActorControlDelegate>? actorControlHook;

    private int  multiStreak;
    private long lastKillTick;
    private int  spree;
    private bool wasPvP;
    private uint lastTerritory;
    private bool aceFired;
    private bool anyDeathYet;
    // Kills without dying for every player we have seen kill, so killing one of them on a spree is a shutdown
    private readonly Dictionary<uint, int> sprees = [];

    private readonly Queue<Callout> queue = new();
    private long lastAnnounceTick;

    // Read by the overlay; tick of the last callout and which one it was
    public long     ShownAtTick { get; private set; }
    public Callout? Shown       { get; private set; }

    public PvpKillHandler(Configuration config, IClientState clientState, IObjectTable objectTable,
                          IFramework framework, IGameInteropProvider gameInterop, IPluginLog log)
    {
        this.config      = config;
        this.clientState = clientState;
        this.objectTable = objectTable;
        this.framework   = framework;
        this.log         = log;

        // Off unless the feature is on and we are in PvP; OnUpdate flips it
        actorControlHook = Hooks.TryCreate<ActorControlDelegate>(
            (nint)PacketDispatcher.MemberFunctionPointers.HandleActorControlPacket, OnActorControl, gameInterop, log,
            "PvpKill: actor-control hook failed, the kill announcer is unavailable", enable: false);

        framework.Update += OnUpdate;
    }

    public bool IsAvailable => actorControlHook != null;

    private void ResetMatch()
    {
        multiStreak = 0;
        spree       = 0;
        aceFired    = false;
        anyDeathYet = false;
        sprees.Clear();
        queue.Clear();
    }

    private void OnUpdate(IFramework _)
    {
        // The Wolves' Den Pier counts as PvP too, so queuing from there never leaves PvP; a zone change marks a new match
        var pvp = clientState.IsPvP;
        if (pvp != wasPvP || clientState.TerritoryType != lastTerritory)
        {
            wasPvP        = pvp;
            lastTerritory = clientState.TerritoryType;
            ResetMatch();
        }

        if (queue.Count > 0 && Environment.TickCount64 - lastAnnounceTick >= CalloutGapMs)
            Play(queue.Dequeue());

        actorControlHook.SetEnabled(config.PvpKillEnabled && pvp);
    }

    private void OnActorControl(uint entityId, uint category, uint p1, uint p2, uint p3, uint p4,
                                uint p5, uint p6, uint p7, uint p8, GameObjectId targetId, bool isRecorded)
    {
        actorControlHook!.Original(entityId, category, p1, p2, p3, p4, p5, p6, p7, p8, targetId, isRecorded);
        // isRecorded means "captured for the duty recorder", so it is set on live packets too; never filter on it
        if (category != DeathCategory) return;

        try { OnDeath(entityId, p1); }
        catch (Exception ex) { log.Warning(ex, "PvpKill: death packet handling failed"); }
    }

    private void OnDeath(uint victimId, uint killerId)
    {
        var localId = objectTable.LocalPlayer?.EntityId ?? 0;
        if (localId == 0) return;

        var firstDeath = !anyDeathYet;
        anyDeathYet = true;

        var mine          = IsMine(killerId, localId);
        var victimSpree   = sprees.GetValueOrDefault(victimId);
        var killerOwnerId = OwnerOf(killerId);
        sprees.Remove(victimId);
        // No killer (falling off the map and the like) is nobody's spree
        if (killerId is not (0 or GameConstants.InvalidEntityId))
            sprees[killerOwnerId] = sprees.GetValueOrDefault(killerOwnerId) + 1;

        if (victimId == localId)
        {
            multiStreak = 0;
            spree       = 0;
            return;
        }

        if (mine) OnOwnKill(firstDeath, victimSpree);
        if (IsOn(Ace) && clientState.IsPvP) CheckAce();
    }

    private void OnOwnKill(bool firstBlood, int victimSpree)
    {
        var now       = Environment.TickCount64;
        var windowSec = multiStreak == 4 ? Math.Max(config.PvpKillWindowSeconds, PentaWindowSeconds) : config.PvpKillWindowSeconds;
        multiStreak   = now - lastKillTick <= windowSec * 1000L ? multiStreak + 1 : 1;
        lastKillTick  = now;
        spree++;

        // League order: the multikill first, then whatever else this kill earned.
        // A plain KILL only plays when the kill earned nothing else, even if what it earned is switched off.
        var earned = new List<Callout>();
        if (multiStreak >= 2 && multiStreak <= Multikills.Length)
            earned.Add(Multikills[multiStreak - 1]);
        if (spree >= SpreeStart)
            earned.Add(Sprees[Math.Min(spree - SpreeStart, Sprees.Length - 1)]);
        if (victimSpree >= SpreeStart)
            earned.Add(Shutdown);
        if (firstBlood && clientState.IsPvP)
            earned.Add(FirstBlood);
        if (earned.Count == 0)
            earned.Add(Multikills[0]);

        foreach (var c in earned)
            if (IsOn(c)) Enqueue(c);
    }

    // A kill by something we own (e.g. a machinist turret) counts as ours
    private bool IsMine(uint killerId, uint localId) => OwnerOf(killerId) == localId;

    private uint OwnerOf(uint entityId)
    {
        var obj = objectTable.SearchByEntityId(entityId);
        return obj != null && obj.OwnerId is not (0 or GameConstants.InvalidEntityId) ? obj.OwnerId : entityId;
    }

    // Enemies are the players outside our party. Any alliance member means a large-scale mode, where Ace is skipped.
    private void CheckAce()
    {
        var players = objectTable.OfType<IPlayerCharacter>().ToList();
        if (players.Any(p => p.StatusFlags.HasFlag(StatusFlags.AllianceMember))) return;

        var localId = objectTable.LocalPlayer?.EntityId ?? 0;
        var enemies = players.Where(p => p.EntityId != localId && !p.StatusFlags.HasFlag(StatusFlags.PartyMember)).ToList();
        var allDown = enemies.Count >= AceTeamSize && enemies.All(p => p.CurrentHp == 0);

        // Re-arms on the next enemy death that leaves someone standing
        if (!allDown) { aceFired = false; return; }
        if (aceFired) return;
        aceFired = true;
        Enqueue(Ace);
    }

    private void Enqueue(Callout callout)
    {
        if (queue.Count < MaxQueued) queue.Enqueue(callout);
    }

    private void Play(Callout callout)
    {
        lastAnnounceTick = Environment.TickCount64;
        if (config.PvpKillSound)
            SoundEngine.PlayConfigured("", callout.Sound, config.PvpKillVolume);
        if (config.PvpKillShowText)
        {
            Shown       = callout;
            ShownAtTick = Environment.TickCount64;
        }
    }

    // Settings preview; plays right away and honours the sound/text toggles
    public void Test(Callout callout) => Play(callout);

    public void Dispose()
    {
        framework.Update -= OnUpdate;
        actorControlHook?.Dispose();
    }
}
