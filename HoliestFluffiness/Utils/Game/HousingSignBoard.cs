using System;
using System.Text;
using System.Text.RegularExpressions;
using FFXIVClientStructs.FFXIV.Component.GUI;

namespace HoliestFluffiness;

// The housing placard (HousingSignBoard): its text and the plot it describes
internal static unsafe class HousingSignBoard
{
    // "Plot 29, 4th Ward, Mist (Medium)"
    private static readonly Regex LocationRx = new(@"Plot (\d+), (\d+)\w+ Ward, ([^(\r\n]+)", RegexOptions.Compiled);

    // District (normalised), ward and plot from the placard text, or null when it has no location line
    internal static (string District, int Ward, int Plot)? ParseLocation(string text)
    {
        var m = LocationRx.Match(text);
        if (!m.Success) return null;
        return (HousingDistricts.Normalize(m.Groups[3].Value.Trim()), int.Parse(m.Groups[2].Value), int.Parse(m.Groups[1].Value));
    }

    // The placard's AtkValue layout isn't documented, so rather than hardcode indices this gathers
    // every string the addon holds (AtkValues plus visible text nodes) and lets the regexes find
    // what they need. Each piece goes on its own line so the line-anchored patterns work.
    internal static string ReadAllText(AtkUnitBase* addon)
    {
        var sb = new StringBuilder();

        for (var i = 0; i < addon->AtkValuesCount; i++)
        {
            var s = Addons.ReadAtkString(&addon->AtkValues[i]);
            if (!string.IsNullOrEmpty(s)) sb.Append(s).Append('\n');
        }

        for (var i = 0; i < addon->UldManager.NodeListCount; i++)
        {
            var node = addon->UldManager.NodeList[i];
            if (node == null || node->Type != NodeType.Text) continue;
            var s = ((AtkTextNode*)node)->NodeText.ToString();
            if (!string.IsNullOrEmpty(s)) sb.Append(s).Append('\n');
        }

        return sb.ToString();
    }
}

// Says when to re-read an addon that fills in over a few frames: at once when a new instance opens, then every
// interval while it stays open
internal sealed unsafe class AddonPoller(long intervalMs)
{
    private nint lastAddon;
    private long nextReadMs;

    public bool ShouldRead(AtkUnitBase* addon)
    {
        if (addon == null) { lastAddon = 0; return false; }
        var now = Environment.TickCount64;
        if ((nint)addon == lastAddon && now < nextReadMs) return false;
        lastAddon  = (nint)addon;
        nextReadMs = now + intervalMs;
        return true;
    }
}
