using System;
using System.Numerics;
using Dalamud.Game.ClientState.Objects.Types;
using Dalamud.Plugin.Services;

namespace HoliestFluffiness;

// Object table searches
internal static class GameObjects
{
    // Nearest targetable object within range that matches, or null
    internal static IGameObject? FindNearest(IObjectTable objectTable, Vector3 from, float range, Func<IGameObject, bool> predicate)
    {
        IGameObject? best = null;
        var bestDistSq = range * range;
        foreach (var obj in objectTable)
        {
            if (!obj.IsTargetable || !predicate(obj)) continue;
            var distSq = Vector3.DistanceSquared(from, obj.Position);
            if (distSq >= bestDistSq) continue;
            bestDistSq = distSq;
            best = obj;
        }
        return best;
    }
}
