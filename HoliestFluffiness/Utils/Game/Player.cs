using System.Collections.Concurrent;
using System.Diagnostics.CodeAnalysis;
using Dalamud.Game.ClientState.Objects.SubKinds;
using Dalamud.Plugin.Services;

namespace HoliestFluffiness;

// Local player and per-character identity
internal static class Player
{
    // Null while the world sheet row is unresolvable, which happens briefly during zone/login
    // Cached per world: nearby scans call this per player and world names never change
    private static readonly ConcurrentDictionary<uint, string> worldNames = new();

    internal static string? WorldName(IPlayerCharacter player)
    {
        var id = player.HomeWorld.RowId;
        if (worldNames.TryGetValue(id, out var cached)) return cached;
        var name = player.HomeWorld.ValueNullable?.Name.ExtractText();
        if (!string.IsNullOrEmpty(name)) worldNames[id] = name;
        return name;
    }

    // Canonical "Name@World" identity used as the key for every per-character store.
    internal static string CharacterKey(IPlayerCharacter player) =>
        $"{player.Name.TextValue}@{WorldName(player)}";

    // Stays the same through renames and world transfers
    internal static unsafe long ContentId(IPlayerCharacter player) =>
        (long)((FFXIVClientStructs.FFXIV.Client.Game.Character.Character*)player.Address)->ContentId;

    internal static string? CurrentKey(IObjectTable objectTable) =>
        TryGetLocal(objectTable, out var player) ? CharacterKey(player) : null;

    // OnlineStatus row for the AFK marker, set by /afk or by idling
    internal const uint AfkOnlineStatus = 17;

    internal static bool IsAfk(IPlayerCharacter player) => player.OnlineStatus.RowId == AfkOnlineStatus;

    // False means not logged in or mid-transition
    internal static bool TryGetLocal(IObjectTable objectTable, [NotNullWhen(true)] out IPlayerCharacter? player)
    {
        player = objectTable.LocalPlayer;
        return player != null;
    }
}
