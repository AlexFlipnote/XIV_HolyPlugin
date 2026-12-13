using System;
using Dalamud.Bindings.ImGui;
using Dalamud.Game.Gui.Dtr;
using Dalamud.Game.Text.SeStringHandling;
using Dalamud.Plugin.Services;
using FFXIVClientStructs.FFXIV.Component.GUI;

namespace HoliestFluffiness;

// A server info bar entry that only writes on change, starts hidden, and keeps its tooltip live while hovered.
// The title is what users see in Dalamud's bar settings, so changing it resets their order and visibility.
internal sealed unsafe class DtrEntry : IDisposable
{
    private readonly IDtrBarEntry entry;
    private readonly NativeTooltip liveTooltip = new(256);
    private string? lastText;
    private string? lastTooltip;

    public DtrEntry(IDtrBar dtrBar, string title)
    {
        entry = dtrBar.Get(title);
        entry.Shown = false;
    }

    public bool Shown
    {
        get => entry.Shown;
        set { if (entry.Shown != value) entry.Shown = value; }
    }

    public Action<DtrInteractionEvent>? OnClick
    {
        set => entry.OnClick = value;
    }

    public void SetText(string text)
    {
        if (text == lastText) return;
        lastText   = text;
        entry.Text = text;
    }

    // For coloured text; the caller decides when it changed
    public void SetText(SeString text)
    {
        lastText   = null;
        entry.Text = text;
    }

    // Empty or null clears the tooltip
    public void SetTooltip(string? text)
    {
        if (string.IsNullOrEmpty(text)) text = null;
        if (text == lastTooltip) return;
        lastTooltip   = text;
        entry.Tooltip = text != null ? (SeString)text : null;
        if (text != null) RefreshIfHovered(text);
    }

    // Dalamud only pushes a bar tooltip to the game on mouse over, so one that changes while hovered goes stale.
    // While hovered, re-show it ourselves on the entry's text node so it follows the text.
    private void RefreshIfHovered(string text)
    {
        var (min, max) = entry.ScreenBounds;
        var mouse = ImGui.GetIO().MousePos;
        if (mouse.X < min.X || mouse.X > max.X || mouse.Y < min.Y || mouse.Y > max.Y) return;

        var addon = Addons.GetAddon(AddonNames.Dtr);
        if (addon == null || !addon->IsVisible) return;

        // The entry's text node is the one sitting at the left edge of its bounds
        for (var i = 0; i < addon->UldManager.NodeListCount; i++)
        {
            var node = addon->UldManager.NodeList[i];
            if (node == null || node->Type != NodeType.Text || !node->IsVisible()) continue;
            if (Math.Abs(node->ScreenX - min.X) > 1f || node->ScreenY < min.Y - 1f || node->ScreenY > max.Y) continue;
            liveTooltip.Show((ushort)addon->Id, node, text);
            return;
        }
    }

    public void Dispose()
    {
        entry.OnClick = null;
        entry.Remove();
        liveTooltip.Hide(); // the game may still point at our buffer
        liveTooltip.Dispose();
    }
}
