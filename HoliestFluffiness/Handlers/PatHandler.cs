using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Numerics;
using System.Text.Json;
using System.Threading.Tasks;
using Dalamud.Game.ClientState.Objects.Enums;
using Dalamud.Game.ClientState.Objects.SubKinds;
using Dalamud.Game.ClientState.Objects.Types;
using Dalamud.Game.Gui.FlyText;
using Dalamud.Game.Gui.Toast;
using Dalamud.Game.Text.SeStringHandling;
using Dalamud.Hooking;
using Dalamud.Plugin.Services;
using BattleChara = FFXIVClientStructs.FFXIV.Client.Game.Character.BattleChara;
using BattleLog = FFXIVClientStructs.FFXIV.Client.Game.BattleLog;
using PlayerState = FFXIVClientStructs.FFXIV.Client.Game.UI.PlayerState;

namespace HoliestFluffiness.Handlers;

public enum PatKind { Pat, Dote, Hug }

// Counts the pats, dotes and hugs people give you, rewards them, and runs the combo.
// The emote hook, emote ids and fly text wording are from Pat Me (MIT, Copyright (c) 2022 MgAl2O4).
public sealed unsafe class PatHandler : IDisposable
{
    public static readonly PatKind[] Kinds = Enum.GetValues<PatKind>();

    // From: the combo it starts at. Sparkle: 0 for none, up to 4
    public sealed record Tier(int From, string Pat, string Dote, string Hug, Vector4 Color, int Sparkle)
    {
        public string Name(PatKind kind) => kind switch
        {
            PatKind.Dote => Dote,
            PatKind.Hug  => Hug,
            _            => Pat,
        };
    }

    public static readonly Tier[] Tiers =
    [
        new(2,  "PAT PAT",      "DOTE DOTE",     "HUG HUG",      Theme.CalloutWhite,  0),
        new(4,  "HEADPATS",     "SMITTEN",       "CUDDLES",      Theme.ColBlue,       1),
        new(6,  "PAT FRENZY",   "LOVE FRENZY",   "SNUGGLE FEST", Theme.CalloutPurple, 2),
        new(10, "PATPOCALYPSE", "LOVEPOCALYPSE", "HUGPOCALYPSE", Theme.CalloutOrange, 3),
        new(15, "PATMAGEDDON",  "DOTEMAGEDDON",  "HUGMAGEDDON",  Theme.CalloutGold,   4),
    ];

    // Below this it's just a pat, not a combo
    public const int MinCombo = 2;

    private const uint ColorNormal  = 0xff00ff00;
    private const uint ColorTrauma  = 0xff0040ff;
    private const uint ColorPerfect = 0xff00d7ff;

    private const float DistantYalms  = 7f;
    private const long  QuickWindowMs = 3000;

    // The "+1 Name" lines: gone after 5 seconds, and never more than 5 of them
    public  const long FeedMs  = 5000;
    private const int  MaxFeed = 5;

    private const int  TestHits  = 16;
    private const long TestGapMs = 300;

    private readonly Configuration config;
    private readonly CharacterDb   characterDb;
    private readonly IClientState  clientState;
    private readonly IObjectTable  objectTable;
    private readonly IFramework    framework;
    private readonly IFlyTextGui   flyTextGui;
    private readonly IToastGui     toastGui;
    private readonly IPluginLog    log;
    private readonly string        patMeConfigPath;

    private delegate void OnEmoteDelegate(ulong unk, ulong instigatorAddr, ushort emoteId, ulong targetId, ulong unk2);
    private readonly Hook<OnEmoteDelegate>? emoteHook;

    private EmoteCountRecord? counts;
    private bool dirty;

    // What this character gave others
    private readonly List<EmoteGivenRecord> given = [];
    private readonly HashSet<EmoteGivenRecord> givenUnsaved = [];

    private readonly Throttle saveGate   = new(5000);
    private readonly Throttle playerGate = new(1000);

    private readonly Queue<long> recentReceived = new();
    private readonly Queue<long> recentGiven    = new();
    private readonly Random      rng            = new();

    private int  testHitsLeft;
    private long nextTestTick;
    private bool testIsGiven;
    private PatKind testKind = PatKind.Hug; // so the first test is a pat

    // Read by the overlay
    public PatCombo Received      { get; } = new();
    public PatCombo Given         { get; } = new();
    public ulong    GivenTargetId { get; private set; } // whoever you patted last, their head gets the text
    public string?  Milestone     { get; private set; }
    public long     MilestoneTick { get; private set; }

    public long ComboWindowMs => config.PatComboWindowSeconds * 1000L;

    // Fly text on someone else goes through the game's battle log, which only takes numbers. So it gets a marker number
    // nobody will ever hit for, and the real text goes in when the game builds the fly text
    private sealed record GivenFlyText(string Word, string Sub, int Total, uint Color);
    private const int FlyMarker = 1_700_000_000;
    private const int FlySlots  = 16;
    private readonly GivenFlyText?[] givenFlyTexts = new GivenFlyText?[FlySlots];
    private int nextFlyText;

    public sealed record FeedLine(string Text, long Tick);

    // Newest first
    private readonly List<FeedLine> feed = [];
    public IReadOnlyList<FeedLine> Feed => feed;

    public bool IsAvailable => emoteHook != null;

    public PatHandler(Configuration config, CharacterDb characterDb, IClientState clientState, IObjectTable objectTable,
                      IFramework framework, IFlyTextGui flyTextGui, IToastGui toastGui, IGameInteropProvider gameInterop,
                      IPluginLog log, string patMeConfigPath)
    {
        this.config          = config;
        this.characterDb     = characterDb;
        this.clientState     = clientState;
        this.objectTable     = objectTable;
        this.framework       = framework;
        this.flyTextGui      = flyTextGui;
        this.toastGui        = toastGui;
        this.log             = log;
        this.patMeConfigPath = patMeConfigPath;

        emoteHook = Hooks.TryCreateFromSignature<OnEmoteDelegate>(Sigs.EmoteReceived, OnEmote, gameInterop, log,
            "Pats: emote hook failed, the pat counter is unavailable", enable: false);

        framework.Update          += OnUpdate;
        clientState.Logout        += OnLogout;
        config.Saved              += SyncHook;
        flyTextGui.FlyTextCreated += OnFlyTextCreated;
        SyncHook();
    }

    public static (string One, string Many) Words(PatKind kind) => kind switch
    {
        PatKind.Dote => ("dote", "dotes"),
        PatKind.Hug  => ("hug", "hugs"),
        _            => ("pat", "pats"),
    };

    public bool IsTracked(PatKind kind) => kind switch
    {
        PatKind.Dote => config.PatTrackDotes,
        PatKind.Hug  => config.PatTrackHugs,
        _            => config.PatTrackPats,
    };

    public static Tier TierFor(int combo) => Tiers.LastOrDefault(t => combo >= t.From) ?? Tiers[0];

    // The ones on yourself borrow the crit style, and the crit sounds would happily go off on every pat
    internal static bool IsPatFlyText(uint color) =>
        (color & 0xffffff) is (ColorNormal & 0xffffff) or (ColorTrauma & 0xffffff) or (ColorPerfect & 0xffffff);

    private static PatKind? KindOf(ushort emoteId) => emoteId switch
    {
        105        => PatKind.Pat,
        146 or 147 => PatKind.Dote,
        112 or 113 => PatKind.Hug, // hug and embrace
        _          => null,
    };

    private void SyncHook() => emoteHook.SetEnabled(config.PatAny);

    private void OnEmote(ulong unk, ulong instigatorAddr, ushort emoteId, ulong targetId, ulong unk2)
    {
        emoteHook!.Original(unk, instigatorAddr, emoteId, targetId, unk2);
        try
        {
            if (KindOf(emoteId) is { } kind && IsTracked(kind)) OnPat(kind, (nint)instigatorAddr, targetId);
        }
        catch (Exception ex) { log.Warning(ex, "Pats: emote handling failed"); }
    }

    private void OnPat(PatKind kind, nint instigator, ulong targetId)
    {
        if (!Player.TryGetLocal(objectTable, out var me)) return;

        if (instigator == me.Address)
        {
            var hasTarget = targetId is not (0 or GameConstants.InvalidEntityId) && targetId != me.GameObjectId;
            if (hasTarget && objectTable.SearchById(targetId) is { } target) OnGiven(kind, me, target);
            return;
        }

        if (targetId != me.GameObjectId) return;
        if (objectTable.CharacterManagerObjects.FirstOrDefault(o => o.Address == instigator) is not IPlayerCharacter from) return;

        if (config.PatComboAny) AddToCombo(Received, kind, config.PatComboSound);
        AddToFeed(from.Name.TextValue);
        LoadCounts(me);
        if (counts == null) return;

        var total = Get(counts, kind) + 1;
        Set(counts, kind, total);
        dirty = true;
        Received.ShowTotal(kind, total);

        if (IsMilestone(total))
        {
            if (config.PatMilestoneToast) ShowNotice(MilestoneLine(kind, total));
            if (config.PatMilestoneText)  ShowSplash(MilestoneLine(kind, total));
        }
        if (config.PatFlyText) ShowFlyText(kind, total, me, from);
    }

    public static int Get(EmoteCountRecord rec, PatKind kind) => kind switch
    {
        PatKind.Dote => rec.Dotes,
        PatKind.Hug  => rec.Hugs,
        _            => rec.Pats,
    };

    private static void Set(EmoteCountRecord rec, PatKind kind, int value)
    {
        switch (kind)
        {
            case PatKind.Dote: rec.Dotes = value; break;
            case PatKind.Hug:  rec.Hugs  = value; break;
            default:           rec.Pats  = value; break;
        }
    }

    public int Total(PatKind kind) => counts == null ? 0 : Get(counts, kind);

    public int TotalGiven(PatKind kind) => given.Sum(r => Get(r, kind));

    private static bool IsMilestone(int total) => total < 25 ? total is 5 or 15 : total % 25 == 0;

    private static string MilestoneLine(PatKind kind, int total) => $"{total} {Words(kind).Many.ToUpperInvariant()}!";

    private void ShowNotice(string text) =>
        toastGui.ShowQuest(text, new QuestToastOptions { Position = QuestToastPosition.Centre, DisplayCheckmark = true, PlaySound = true });

    private void ShowSplash(string text)
    {
        Milestone     = text;
        MilestoneTick = Environment.TickCount64;
    }

    // What to call it, depending on how it happened
    private (string Word, string? Sub, uint Color) Describe(PatKind kind, IGameObject giver, IGameObject receiver, Queue<long> recent)
    {
        var now = Environment.TickCount64;
        recent.Enqueue(now);
        while (now - recent.Peek() > QuickWindowMs) recent.Dequeue();

        var word = Words(kind).One.ToUpperInvariant();
        var them = receiver as IPlayerCharacter;
        if (Vector3.Distance(giver.Position, receiver.Position) > DistantYalms)  return ("Distant " + word, null, ColorNormal);
        if (them != null && Player.IsAfk(them))                                  return ("Sneaky " + word, null, ColorNormal);
        if (them != null && them.StatusFlags.HasFlag(StatusFlags.InCombat))      return ("Calming " + word, null, ColorNormal);
        if (recent.Count >= 6 && kind == PatKind.Pat)                            return ("Quick " + word, "HEAD TRAUMA WARNING !!", ColorTrauma);
        if (recent.Count >= 3)                                                   return ("Quick " + word, null, ColorNormal);
        if (rng.NextSingle() < 0.01f)                                            return ("PERFECT " + word, null, ColorPerfect);
        return (word, null, ColorNormal);
    }

    private void ShowFlyText(PatKind kind, int total, IPlayerCharacter me, IPlayerCharacter from)
    {
        var (word, warning, color) = Describe(kind, from, me, recentReceived);
        var sub = warning ?? (config.PatFlyTextNames ? from.Name.TextValue : " ");

        // Dalamud's AddFlyText writes through StringArrayData.SetValue, broken on some game builds
        try { flyTextGui.AddFlyText(FlyTextKind.DamageCritDh, 0, (uint)total, 0, word, sub, color, 0, 0); }
        catch (InvalidOperationException ex)
        {
            FeatureFaults.Report("PatFlyText", ex, disabled: false);
            log.Warning(ex, "Pats: fly text unavailable (ClientStructs sig broken by a patch).");
        }
    }

    private void ShowGivenFlyText(PatKind kind, int total, IPlayerCharacter me, IGameObject target)
    {
        // Shopkeepers and the like can't take it, the game only does this for things that can fight
        if (target is not IBattleChara || BattleLog.MemberFunctionPointers.AddToScreenLogWithScreenLogKind == null) return;

        var (word, warning, color) = Describe(kind, me, target, recentGiven);
        var slot = nextFlyText++ % givenFlyTexts.Length;
        givenFlyTexts[slot] = new GivenFlyText(word, warning ?? " ", total, color);
        // The heal style is smaller and scrolls away. The crit one is huge and stays put, so quick pats piled up into one blob
        BattleLog.AddToScreenLogWithScreenLogKind((BattleChara*)target.Address, (BattleChara*)me.Address,
            (int)FlyTextKind.Healing, 0, 0, 0, FlyMarker + slot, 0, 0);
    }

    private void OnFlyTextCreated(ref FlyTextKind kind, ref int val1, ref int val2, ref SeString text1, ref SeString text2,
                                  ref uint color, ref uint icon, ref uint damageTypeIcon, ref float yOffset, ref bool handled)
    {
        if (val1 is < FlyMarker or >= FlyMarker + FlySlots) return;
        if (givenFlyTexts[val1 - FlyMarker] is not { } fly) { handled = true; return; }
        val1           = fly.Total;
        text1          = fly.Word;
        text2          = fly.Sub;
        color          = fly.Color;
        icon           = 0;
        damageTypeIcon = 0;
    }

    private void OnGiven(PatKind kind, IPlayerCharacter me, IGameObject target)
    {
        if (!config.PatGivenAny) return;

        // Someone new, so a new combo
        if (GivenTargetId != target.GameObjectId) Given.Reset();
        GivenTargetId = target.GameObjectId;
        if (config.PatGivenCombo) AddToCombo(Given, kind, config.PatGivenSound);

        LoadCounts(me);
        var name = target.Name.TextValue;
        if (counts == null || name.Length == 0) return;
        var rec = target is IPlayerCharacter player
            ? GivenTo(counts.Key, Player.CharacterKey(player), Player.ContentId(player))
            : GivenTo(counts.Key, name, 0);
        Set(rec, kind, Get(rec, kind) + 1);
        givenUnsaved.Add(rec);
        dirty = true;
        Given.ShowTotal(kind, Get(rec, kind));
        if (config.PatGivenFlyText) ShowGivenFlyText(kind, Get(rec, kind), me, target);
    }

    private EmoteGivenRecord GivenTo(string giver, string target, long contentId)
    {
        // By name only for NPCs and the ones from before we stored the id
        var rec = contentId == 0 ? null : given.Find(r => r.ContentId == contentId);
        rec ??= given.Find(r => r.Target == target && (contentId == 0 || r.ContentId == 0));
        if (rec == null)
        {
            var key = EmoteGivenRecord.KeyOf(giver, target);
            // Somebody else had that name first
            if (given.Exists(r => r.Key == key)) key += $"#{contentId}";
            given.Add(rec = new EmoteGivenRecord { Key = key, Giver = giver });
        }
        rec.Target = target;
        if (contentId != 0) rec.ContentId = contentId;
        return rec;
    }

    private void AddToCombo(PatCombo combo, PatKind kind, bool sound)
    {
        EndIfOver(combo, sound);
        combo.Hit(kind);

        // Every pat goes one sound up, and the last one repeats from there
        if (sound)
            SoundEngine.PlayConfigured("", SoundPaths.PatCombo[Math.Min(combo.Count, SoundPaths.PatCombo.Length) - 1], config.PatComboVolume);
    }

    private void EndIfOver(PatCombo combo, bool sound)
    {
        if (combo.EndIfOver(ComboWindowMs) && combo.IsCombo && sound)
            SoundEngine.PlayConfigured("", SoundPaths.PatComboEnd, config.PatComboVolume);
    }

    private void AddToFeed(string name)
    {
        if (!config.PatFeedShow) return;
        feed.Insert(0, new FeedLine($"+1 {name}", Environment.TickCount64));
        if (feed.Count > MaxFeed) feed.RemoveAt(MaxFeed);
    }

    // Settings previews. None of them touch the counts
    public void TestCombo() => StartTest(isGiven: false);
    public void TestGiven() => StartTest(isGiven: true);

    private void StartTest(bool isGiven)
    {
        testIsGiven  = isGiven;
        // The next one you track on every press, so you get to see them all
        for (var i = 1; i <= Kinds.Length; i++)
        {
            var next = Kinds[((int)testKind + i) % Kinds.Length];
            if (!IsTracked(next)) continue;
            testKind = next;
            break;
        }
        testHitsLeft = TestHits;
        nextTestTick = 0;
    }

    public void TestSplash() => ShowSplash(MilestoneLine(PatKind.Pat, 100));

    public void TestVanilla()
    {
        if (config.PatMilestoneToast) ShowNotice(MilestoneLine(PatKind.Pat, 100));
        if (config.PatFlyText && Player.TryGetLocal(objectTable, out var me)) ShowFlyText(PatKind.Pat, 100, me, me);
    }

    // Pretend totals, never saved
    private void TestHit(int hits)
    {
        if (objectTable.LocalPlayer is not { } self) return;
        if (!testIsGiven)
        {
            if (config.PatComboAny) AddToCombo(Received, testKind, config.PatComboSound);
            Received.ShowTotal(testKind, Total(testKind) + hits);
            AddToFeed(self.Name.TextValue);
            return;
        }

        // Nobody else to try it on, so it goes over your own head
        if (GivenTargetId != self.GameObjectId) Given.Reset();
        GivenTargetId = self.GameObjectId;
        if (config.PatGivenCombo) AddToCombo(Given, testKind, config.PatGivenSound);
        Given.ShowTotal(testKind, hits);
        if (config.PatGivenFlyText) ShowGivenFlyText(testKind, hits, self, self);
    }

    private void OnUpdate(IFramework _)
    {
        EndIfOver(Received, config.PatComboSound);
        EndIfOver(Given, config.PatGivenSound);
        feed.RemoveAll(l => Environment.TickCount64 - l.Tick >= FeedMs);

        if (testHitsLeft > 0 && Environment.TickCount64 >= nextTestTick)
        {
            testHitsLeft--;
            nextTestTick = Environment.TickCount64 + TestGapMs;
            TestHit(TestHits - testHitsLeft);
        }

        if (config.PatAny && playerGate.Due() && Player.TryGetLocal(objectTable, out var me)) LoadCounts(me);
        // A crowd can pat a lot faster than the disk wants to hear about it
        if (dirty && saveGate.Due()) Save(inBackground: true);
    }

    private void LoadCounts(IPlayerCharacter me)
    {
        if (string.IsNullOrEmpty(Player.WorldName(me))) return;
        var key = Player.CharacterKey(me);
        var cid = Player.ContentId(me);
        if (counts?.Key == key && (cid == 0 || counts.ContentId == cid)) return;
        Save();
        counts = characterDb.ClaimEmoteCounts(key, cid);
        given.Clear();
        given.AddRange(characterDb.GetEmotesGiven(key));
    }

    private void Save(bool inBackground = false)
    {
        if (!dirty || counts == null) return;
        dirty = false;
        if (!inBackground)
        {
            characterDb.SetEmoteCounts(counts);
            characterDb.SetEmotesGiven(givenUnsaved);
            givenUnsaved.Clear();
            return;
        }

        var copy      = counts.Copy();
        var givenCopy = givenUnsaved.Select(r => (EmoteGivenRecord)r.Copy()).ToList();
        givenUnsaved.Clear();
        Task.Run(() =>
        {
            try
            {
                characterDb.SetEmoteCounts(copy);
                characterDb.SetEmotesGiven(givenCopy);
            }
            catch (Exception ex) { log.Warning(ex, "Pats: saving the counts failed"); }
        });
    }

    private void OnLogout(int type, int code)
    {
        Save();
        counts = null;
        given.Clear();
    }

    // Reads Pat Me's own config and returns what to tell the user. The higher number wins, so running it twice is harmless
    public string ImportPatMe()
    {
        if (!File.Exists(patMeConfigPath)) return "No Pat Me config found on this computer.";
        try
        {
            using var doc = JsonDocument.Parse(File.ReadAllText(patMeConfigPath));
            if (!doc.RootElement.TryGetProperty("EmoteData", out var owners) || owners.ValueKind != JsonValueKind.Array)
                return "That Pat Me config is too old to read, update Pat Me and load it once first.";

            Save();
            var ids = new Dictionary<ulong, string>();
            foreach (var (key, cid) in characterDb.GetAllContentIds()) ids[cid] = key;
            if (Player.TryGetLocal(objectTable, out var me) && !string.IsNullOrEmpty(Player.WorldName(me)))
                ids[PlayerState.Instance()->ContentId] = Player.CharacterKey(me);

            int imported = 0, waiting = 0, skipped = 0;
            foreach (var owner in owners.EnumerateArray())
            {
                var found = ReadPatMeOwner(owner);
                if (found.Pats + found.Dotes + found.Hugs == 0) continue;
                var cid = owner.GetProperty("CID").GetUInt64();
                if (cid == 0) { skipped++; continue; }

                // Never seen them? Then the counts wait under the id until they log in
                var name = owner.GetProperty("Name").GetString() ?? "";
                var key  = ids.GetValueOrDefault(cid) ?? characterDb.FindEmoteKey((long)cid, name) ?? $"{name}#{cid}";
                if (key.Contains('#')) waiting++;
                var rec = characterDb.ClaimEmoteCounts(key, (long)cid);
                rec.ContentId = (long)cid;
                foreach (var kind in Kinds) Set(rec, kind, Math.Max(Get(rec, kind), Get(found, kind)));
                characterDb.SetEmoteCounts(rec);
                imported++;
            }

            counts = null; // picks the new numbers up on the next check
            playerGate.Reset();
            var text = $"Imported {imported} {(imported == 1 ? "character" : "characters")}.";
            if (waiting > 0) text += $" {waiting} of them we haven't seen yet, they get theirs when you log in to them.";
            if (skipped > 0) text += $" Skipped {skipped} that Pat Me has no id for.";
            return text;
        }
        catch (Exception ex)
        {
            log.Warning(ex, "Pats: Pat Me import failed");
            return "Couldn't read the Pat Me config, see /xllog.";
        }
    }

    private static EmoteCountRecord ReadPatMeOwner(JsonElement owner)
    {
        var rec = new EmoteCountRecord();
        foreach (var counter in owner.GetProperty("Counters").EnumerateArray())
        {
            var value = (int)Math.Min(counter.GetProperty("Value").GetUInt32(), int.MaxValue);
            switch (counter.GetProperty("Name").GetString())
            {
                case "Pet":  rec.Pats  = value; break;
                case "Dote": rec.Dotes = value; break;
                case "Hug":  rec.Hugs  = value; break;
            }
        }
        return rec;
    }

    public void Dispose()
    {
        framework.Update          -= OnUpdate;
        clientState.Logout        -= OnLogout;
        config.Saved              -= SyncHook;
        flyTextGui.FlyTextCreated -= OnFlyTextCreated;
        emoteHook?.Dispose();
        Save();
    }
}
