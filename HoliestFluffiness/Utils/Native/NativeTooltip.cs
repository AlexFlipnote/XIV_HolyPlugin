using System;
using System.Runtime.InteropServices;
using System.Text;
using FFXIVClientStructs.FFXIV.Component.GUI;

namespace HoliestFluffiness;

// A game (native) tooltip with text we own. The game keeps reading the buffer while the tooltip is up,
// so it lives as long as this object.
internal sealed unsafe class NativeTooltip(int capacity = 512) : IDisposable
{
    private readonly nint buffer = Marshal.AllocHGlobal(capacity);
    private ushort shownFor;

    public bool IsShown { get; private set; }

    public void Show(ushort addonId, AtkResNode* anchor, string text)
    {
        var stage = AtkStage.Instance();
        if (stage == null) return;
        var bytes = Encoding.UTF8.GetBytes(text);
        var len   = Math.Min(bytes.Length, capacity - 1);
        Marshal.Copy(bytes, 0, buffer, len);
        Marshal.WriteByte(buffer + len, 0);
        stage->TooltipManager.ShowTooltip(addonId, anchor, (byte*)buffer);
        shownFor  = addonId;
        IsShown   = true;
    }

    public void Hide()
    {
        if (!IsShown) return;
        IsShown = false;
        var stage = AtkStage.Instance();
        if (stage != null) stage->TooltipManager.HideTooltip(shownFor);
    }

    public void Dispose() => Marshal.FreeHGlobal(buffer);
}
