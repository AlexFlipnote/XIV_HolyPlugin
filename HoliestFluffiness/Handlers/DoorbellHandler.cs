using System;
using System.Collections.Generic;
using System.Diagnostics;
using Dalamud.Game.ClientState.Objects.SubKinds;
using Dalamud.Game.Text;
using Dalamud.Game.Text.SeStringHandling;
using Dalamud.Game.Text.SeStringHandling.Payloads;
using Dalamud.Plugin.Services;

namespace HoliestFluffiness.Handlers;

public sealed class DoorbellHandler : IDisposable
{
    private readonly IClientState  clientState;
    private readonly IObjectTable  objectTable;
    private readonly IFramework    framework;

    private sealed class KnownPlayer { public string Name = ""; public string World = ""; public uint WorldId; public long LastSeenMs; }
    private readonly Dictionary<uint, KnownPlayer> knownPlayers = new();
    private readonly Stopwatch timeInHouse = new();
    private readonly List<(string Name, string World, uint WorldId)> alreadyHereQueue = new();
    private bool alreadyHereFired;

    // Reused per-scan scratch buffers so OnUpdate allocates nothing on the hot path.
    private readonly HashSet<uint> seen = new();
    private readonly List<uint> expired = new();
    private long nextScanMs;

    private const long ScanIntervalMs = 250;   // full object-table scan at ~4 Hz, not every frame
    private const long LeaveTimeoutMs = 1000;   // consider a player gone after this long unseen


    private readonly Configuration config;
    private bool baselinePending;

    // Off by default for everyone, so the scan only runs while some doorbell output is switched on
    private bool AnyEnabled =>
        config.DoorbellEnterChat || config.DoorbellEnterSound ||
        config.DoorbellLeaveChat || config.DoorbellLeaveSound ||
        config.DoorbellAlreadyHereChat || config.DoorbellAlreadyHereSound;

    private readonly IChatGui chatGui;

    public DoorbellHandler(Configuration config, IClientState clientState, IObjectTable objectTable, IFramework framework, IChatGui chatGui)
    {
        this.config        = config;
        this.chatGui       = chatGui;
        this.clientState   = clientState;
        this.objectTable   = objectTable;
        this.framework     = framework;

        clientState.TerritoryChanged += OnTerritoryChanged;
        OnTerritoryChanged((uint)clientState.TerritoryType);
    }

    private void OnTerritoryChanged(uint territory)
    {
        knownPlayers.Clear();
        alreadyHereQueue.Clear();
        alreadyHereFired = false;
        nextScanMs = 0;
        timeInHouse.Stop();
        framework.Update -= OnUpdate;

        if (HousingDistricts.DoorbellTerritories.Contains(territory))
        {
            timeInHouse.Restart();
            framework.Update += OnUpdate;
        }
    }

    private void OnUpdate(IFramework fw)
    {
        var nowMs = timeInHouse.ElapsedMilliseconds;
        if (nowMs < nextScanMs) return;
        nextScanMs = nowMs + ScanIntervalMs;

        if (!AnyEnabled)
        {
            // Forget who is here; if it is switched on mid-visit, the next scan is a silent baseline
            // instead of announcing everyone in the house as having just walked in
            if (knownPlayers.Count > 0) knownPlayers.Clear();
            baselinePending = nowMs > 2000;
            return;
        }
        var baseline = baselinePending;
        baselinePending = false;

        seen.Clear();

        // Indexes 0-199 only: real players. Client objects above that are local copies (GPose, cutscenes).
        foreach (var obj in objectTable.CharacterManagerObjects)
        {
            if (obj is not IPlayerCharacter pc) continue;
            if (obj.ObjectIndex == 0) continue; // yourself

            var id = obj.EntityId;
            seen.Add(id);

            if (!knownPlayers.ContainsKey(id))
            {
                var worldId = pc.HomeWorld.RowId;
                var world   = Player.WorldName(pc) ?? "";
                var name    = pc.Name.TextValue;
                knownPlayers[id] = new KnownPlayer { Name = name, World = world, WorldId = worldId, LastSeenMs = nowMs };

                if (baseline) continue;
                if (nowMs > 2000)
                    OnEntered(name, worldId);
                else
                    alreadyHereQueue.Add((name, world, worldId));
            }
            else
            {
                knownPlayers[id].LastSeenMs = nowMs;
            }
        }

        expired.Clear();
        foreach (var kv in knownPlayers)
            if (!seen.Contains(kv.Key) && nowMs - kv.Value.LastSeenMs > LeaveTimeoutMs)
                expired.Add(kv.Key);
        foreach (var id in expired)
        {
            var player = knownPlayers[id];
            OnLeft(player.Name, player.WorldId);
            knownPlayers.Remove(id);
        }

        if (!alreadyHereFired && alreadyHereQueue.Count > 0 && nowMs > 2000)
        {
            alreadyHereFired = true;
            OnAlreadyHere(alreadyHereQueue);
            alreadyHereQueue.Clear();
        }
    }

    // ── Output ─────────────────────────────────────────────────────────────────

    private void OnEntered(string name, uint worldId)
    {
        if (config.DoorbellEnterSound)
            SoundEngine.PlayConfigured(config.DoorbellEnterSoundPath, SoundPaths.DoorbellEnter, config.DoorbellEnterSoundVolume);
        if (config.DoorbellEnterChat)
            PrintChat(name, worldId, config.DoorbellEnterText);
    }

    private void OnLeft(string name, uint worldId)
    {
        if (config.DoorbellLeaveSound)
            SoundEngine.PlayConfigured(config.DoorbellLeaveSoundPath, SoundPaths.DoorbellLeave, config.DoorbellLeaveSoundVolume);
        if (config.DoorbellLeaveChat)
            PrintChat(name, worldId, config.DoorbellLeaveText);
    }

    private void OnAlreadyHere(List<(string Name, string World, uint WorldId)> players)
    {
        if (config.DoorbellAlreadyHereSound)
            SoundEngine.PlayConfigured(config.DoorbellAlreadyHereSoundPath, SoundPaths.DoorbellEnter, config.DoorbellAlreadyHereSoundVolume);
        if (config.DoorbellAlreadyHereChat)
            foreach (var p in players)
                PrintChat(p.Name, p.WorldId, config.DoorbellAlreadyHereText);
    }

    // Config UI Test button; which: 0=enter, 1=already-here, 2=leave
    public void Test(int which)
    {
        var (chat, sound, text, soundPath, defaultRel, vol) = which switch
        {
            1 => (config.DoorbellAlreadyHereChat, config.DoorbellAlreadyHereSound, config.DoorbellAlreadyHereText,
                  config.DoorbellAlreadyHereSoundPath, SoundPaths.DoorbellEnter, config.DoorbellAlreadyHereSoundVolume),
            2 => (config.DoorbellLeaveChat, config.DoorbellLeaveSound, config.DoorbellLeaveText,
                  config.DoorbellLeaveSoundPath, SoundPaths.DoorbellLeave, config.DoorbellLeaveSoundVolume),
            _ => (config.DoorbellEnterChat, config.DoorbellEnterSound, config.DoorbellEnterText,
                  config.DoorbellEnterSoundPath, SoundPaths.DoorbellEnter, config.DoorbellEnterSoundVolume),
        };

        if (sound)
            SoundEngine.PlayConfigured(soundPath, defaultRel, vol);
        if (chat)
        {
            var player  = objectTable.LocalPlayer;
            var name    = player?.Name.TextValue ?? "Firstname Lastname";
            var worldId = player?.HomeWorld.RowId ?? 0;
            PrintChat(name, worldId, text);
        }
    }

    // Every "<player>" token in the user template becomes a clickable player link
    private void PrintChat(string name, uint worldId, string template)
    {
        var builder = new SeStringBuilder().AddText("[Doorbell] ");
        var parts = System.Text.RegularExpressions.Regex.Split(template, "<player>", System.Text.RegularExpressions.RegexOptions.IgnoreCase);
        for (int i = 0; i < parts.Length; i++)
        {
            if (i > 0) builder.Add(new PlayerPayload(name, worldId));
            if (parts[i].Length > 0) builder.AddText(parts[i]);
        }
        chatGui.Print(new XivChatEntry { Message = builder.Build() });
    }

    public void Dispose()
    {
        clientState.TerritoryChanged -= OnTerritoryChanged;
        framework.Update             -= OnUpdate;
    }
}
