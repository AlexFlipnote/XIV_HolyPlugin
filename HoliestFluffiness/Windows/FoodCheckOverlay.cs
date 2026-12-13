using System.Numerics;
using Dalamud.Bindings.ImGui;
using Dalamud.Plugin.Services;
using FFXIVClientStructs.FFXIV.Client.UI;
using HoliestFluffiness.Handlers;

namespace HoliestFluffiness.Windows;

public class FoodCheckOverlay : HfOverlayWindow
{
    private readonly Configuration config;
    private readonly FoodCheckHandler handler;
    private readonly IGameGui gameGui;


    public FoodCheckOverlay(Configuration config, FoodCheckHandler handler, IGameGui gameGui)
        : base("##HFFoodCheckOverlay")
    {
        this.config  = config;
        this.handler = handler;
        this.gameGui = gameGui;
    }


    public override void PreOpenCheck()
    {
        IsOpen = config.FoodCheckHighlight && handler.IsValid;
    }

    public override unsafe void Draw()
    {
        var pParty   = (AddonPartyList*)gameGui.GetAddonByName(AddonNames.PartyList).Address;
        var drawList = ImGui.GetWindowDrawList();

        foreach (var entry in handler.GetEntries())
        {
            if (entry.HudSlot is < 0 or > 7) continue;
            var color = entry.RemainingSeconds == 0 ? Theme.ColRed : Theme.ColWarning;
            var label = entry.RemainingSeconds == 0 ? "No food!" : $"Food: {entry.RemainingSeconds / 60}m left";
            DrawMember(entry, pParty, drawList, color, label);
        }
    }

    private static unsafe void DrawMember(FoodCheckEntry entry, AddonPartyList* pList,
        ImDrawListPtr drawList, Vector4 color, string label)
    {
        if ((nint)pList == nint.Zero || !Addons.IsAddonVisible(&pList->AtkUnitBase)) return;

        if (!Addons.TryGetPartyRowRect(pList, entry.HudSlot, out var min, out var max, out var rounding, out var scale)) return;
        OverlayDraw.DrawHighlightRect(drawList, min, max, rounding, color, label, pulse: true, scale);
    }
}
