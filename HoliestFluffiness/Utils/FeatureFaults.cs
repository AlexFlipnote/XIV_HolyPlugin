using System;
using System.Collections.Generic;

namespace HoliestFluffiness;

// Runtime failures features caught and survived, shown in the /hdebug Debug tab.
// Disabled = the feature turned itself off until the next load.
internal static class FeatureFaults
{
    internal sealed class Entry(string key)
    {
        public string   Key      { get; } = key;
        public string   Reason   { get; set; } = "";
        public bool     Disabled { get; set; }
        public int      Count    { get; set; }
        public DateTime First    { get; set; }
        public DateTime Last     { get; set; }
    }

    private static readonly Dictionary<string, Entry> entries = [];
    private static readonly object gate = new();

    internal static void Report(string key, Exception ex, bool disabled) => Report(key, ex.Message, disabled);

    internal static void Report(string key, string reason, bool disabled)
    {
        lock (gate)
        {
            if (!entries.TryGetValue(key, out var e))
            {
                e = new Entry(key) { First = DateTime.Now };
                entries[key] = e;
            }
            e.Reason   = reason;
            e.Disabled |= disabled;
            e.Count++;
            e.Last = DateTime.Now;
        }
    }

    internal static List<Entry> Snapshot()
    {
        lock (gate)
            return [.. entries.Values];
    }

    internal static void Clear()
    {
        lock (gate) entries.Clear();
    }
}
