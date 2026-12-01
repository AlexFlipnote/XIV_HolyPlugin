using System;
using System.Collections.Generic;
using System.IO;
using Dalamud.Hooking;

namespace HoliestFluffiness;

// Every native hook the plugin tries to create, successful or not, for the /hdebug Debug tab.
// Common.TryCreateHook* record here on their own; a handler that builds a hook by hand calls Record itself.
internal static class HookRegistry
{
    internal sealed record Entry(string Owner, string Name, IDalamudHook? Hook, string? Error);

    private static readonly List<Entry> entries = [];
    private static readonly object gate = new();

    internal static void Record(string callerFile, string name, IDalamudHook? hook, Exception? error = null)
    {
        var owner = Path.GetFileNameWithoutExtension(callerFile);
        lock (gate) entries.Add(new Entry(owner, name, hook, error?.Message));
    }

    // Delegate type names make decent hook names once the noise is gone
    internal static string NameOf<T>() where T : Delegate
    {
        var n = typeof(T).Name;
        return n.EndsWith("Delegate", StringComparison.Ordinal) ? n[..^"Delegate".Length] : n;
    }

    internal static List<Entry> Snapshot()
    {
        lock (gate) return [.. entries];
    }

    internal static void Clear()
    {
        lock (gate) entries.Clear();
    }
}
