using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using Dalamud.Bindings.ImGui;
using Dalamud.Game.ClientState.Conditions;
using Dalamud.Game.ClientState.Objects.SubKinds;
using Dalamud.Plugin.Services;
using FFXIVClientStructs.FFXIV.Client.System.Input;
using FFXIVClientStructs.FFXIV.Client.UI;
using FFXIVClientStructs.FFXIV.Client.UI.Agent;
using FFXIVClientStructs.FFXIV.Component.GUI;
using HoliestFluffiness.Handlers;

namespace HoliestFluffiness.Windows;

// Dots on the minimap and the big map for the people NearbyHandler picked out. The minimap maths is from Mini-Mappingway
// (MIT, Copyright (c) 2022 jaycewhite), who did the painful part of finding out which node means what.
public sealed class NearbyMapOverlay(Configuration config, NearbyHandler handler, NearbySelection selection,
    IObjectTable objectTable, ICondition condition, IClientState clientState)
{
    private const float MapSize      = 218f;
    private const float RadiusFactor = 0.315f; // of MapSize, the round part without the frame
    private const float CentreLift   = 5f;     // the player arrow sits a bit above the real middle

    private const float MinHoverRadius = 7f; // small dots are a pain to hit otherwise
    private const int   MaxNames       = 15;
    private const float ClickSlack     = 5f; // moved further than this and it was a map drag

    private static readonly uint OutlineColour = ImGui.ColorConvertFloat4ToU32(new Vector4(0f, 0f, 0f, 0.8f));
    private static readonly uint HighlightOutline = ImGui.ColorConvertFloat4ToU32(Vector4.One);

    private readonly record struct Minimap(Vector2 Centre, float Radius, float PixelsPerYalm, float Rotation);

    // Origin is where world 0,0 lands on screen, which can be well outside the window
    private readonly record struct BigMap(Vector2 Origin, Vector2 PixelsPerYalm, Vector2 ClipMin, Vector2 ClipMax);

    // Whoever is under the mouse this frame
    private readonly List<(IPlayerCharacter Player, MapDotKind Kind, float Distance)> hovered = [];
    private readonly List<(IPlayerCharacter Player, MapDotKind Kind, bool Highlight)> dots = [];

    private bool    wasMouseDown;
    private ulong?  pressedId;
    private Vector2 pressedAt;

    public void Draw()
    {
        hovered.Clear();
        if (!config.NearbyMinimapAny) return;
        if (clientState.IsPvP || condition[ConditionFlag.PvPDisplayActive] || Conditions.IsBetweenAreas(condition)) return;
        if (config.NearbyMinimapHideInCombat && condition[ConditionFlag.InCombat]) return;

        selection.KeepAlive();
        CollectDots();

        var dl = ImGui.GetBackgroundDrawList(ImGui.GetMainViewport());
        if (TryGetMinimap(out var minimap)) DrawMinimap(dl, minimap);
        if (config.NearbyBigMapEnabled && TryGetBigMap(out var bigMap)) DrawBigMap(dl, bigMap);

        // Closest first, that's the one a click is for
        hovered.Sort((a, b) => a.Distance.CompareTo(b.Distance));
        if (hovered.Count > 0) selection.Hover(hovered[0].Player.GameObjectId);
        HandleClick();
        if (hovered.Count > 0) DrawNames();
    }

    // The hovered and locked ones go last so they end up on top, and show even if their group isn't ticked
    private void CollectDots()
    {
        dots.Clear();
        foreach (var dot in handler.MapDots)
            if (dot.GameObjectId != selection.HoveredId && dot.GameObjectId != selection.PinnedId && GetPlayer(dot) is { } player)
                dots.Add((player, dot.Kind, false));

        AddHighlight(selection.PinnedId);
        if (selection.HoveredId != selection.PinnedId) AddHighlight(selection.HoveredId);
    }

    private void AddHighlight(ulong? id)
    {
        if (id is not { } wanted || objectTable.SearchById(wanted) is not IPlayerCharacter player) return;
        var kind = handler.MapDots.FirstOrDefault(d => d.GameObjectId == wanted).Kind; // Other when they have no dot
        dots.Add((player, kind, true));
    }

    // ImGui never hears about clicks on the game itself, so ask the game. It gets the click too, which keeps
    // dragging the map working when you happen to start on a dot.
    private unsafe void HandleClick()
    {
        var input = UIInputData.Instance();
        if (input == null) return;
        var down = (input->CursorInputs.MouseButtonHeldFlags & MouseButtonFlags.LBUTTON) != 0;
        var top  = hovered.Count > 0 ? hovered[0].Player.GameObjectId : (ulong?)null;

        if (down && !wasMouseDown)
        {
            pressedId = top;
            pressedAt = ImGui.GetMousePos();
        }
        else if (!down && wasMouseDown)
        {
            if (pressedId is { } id && id == top && Vector2.Distance(pressedAt, ImGui.GetMousePos()) <= ClickSlack)
                selection.TogglePin(id);
            pressedId = null;
        }
        wasMouseDown = down;
    }

    private void DrawMinimap(ImDrawListPtr dl, Minimap view)
    {
        if (!Player.TryGetLocal(objectTable, out var local)) return;
        var mouse = MouseOn(AddonNames.NaviMap);

        foreach (var dot in dots)
        {
            var offset = (WorldPos(dot.Player) - new Vector2(local.Position.X, local.Position.Z)) * view.PixelsPerYalm;
            if (view.Rotation != 0f) offset = Vector2.Transform(offset, Matrix3x2.CreateRotation(view.Rotation));

            // Too far out sticks to the edge, same as the game's own markers
            var distance = offset.Length();
            if (distance > view.Radius) offset *= view.Radius / distance;

            DrawDot(dl, view.Centre + offset, dot.Player, dot.Kind, dot.Highlight, mouse);
        }
    }

    private void DrawBigMap(ImDrawListPtr dl, BigMap view)
    {
        // The clip rect only hides dots, they could still be hovered outside of it
        var mouse = MouseOn(AddonNames.AreaMap);
        if (mouse is { } m && (m.X < view.ClipMin.X || m.Y < view.ClipMin.Y || m.X > view.ClipMax.X || m.Y > view.ClipMax.Y))
            mouse = null;

        dl.PushClipRect(view.ClipMin, view.ClipMax, true);
        foreach (var dot in dots)
            DrawDot(dl, view.Origin + WorldPos(dot.Player) * view.PixelsPerYalm, dot.Player, dot.Kind, dot.Highlight, mouse);
        dl.PopClipRect();
    }

    private void DrawDot(ImDrawListPtr dl, Vector2 pos, IPlayerCharacter player, MapDotKind kind, bool highlight, Vector2? mouse)
    {
        float ownSize = SizeOf(kind);
        float size    = highlight ? config.NearbyMapSizeHighlight ?? config.NearbyMinimapDotSize : ownSize;

        // Counts its own size too, or a smaller highlight shrinks away from the mouse and flickers
        var hoverRadius = Math.Max(Math.Max(size, ownSize), MinHoverRadius);
        if (mouse is { } m && Vector2.Distance(m, pos) is var distance && distance <= hoverRadius)
            hovered.Add((player, kind, distance));

        dl.AddCircleFilled(pos, size, ImGui.ColorConvertFloat4ToU32(highlight ? config.NearbyMapColHighlight : ColourOf(kind)));
        dl.AddCircle(pos, size, highlight ? HighlightOutline : OutlineColour);
    }

    // Slots get reused, so make sure it's still the same person
    private IPlayerCharacter? GetPlayer(MapDot dot) =>
        objectTable[dot.ObjectIndex] is IPlayerCharacter player && player.GameObjectId == dot.GameObjectId ? player : null;

    private static Vector2 WorldPos(IPlayerCharacter player) => new(player.Position.X, player.Position.Z);

    // Null when a window, ours or the game's, is between the mouse and that map
    private static unsafe Vector2? MouseOn(string addonName)
    {
        if (ImGui.GetIO().WantCaptureMouse) return null;
        var stage = AtkStage.Instance();
        if (stage == null || stage->AtkCollisionManager == null) return null;
        var top = stage->AtkCollisionManager->IntersectingAddon;
        return top == null || top == Addons.GetAddon(addonName) ? ImGui.GetMousePos() : null;
    }

    // Everyone under the mouse, dots pile up fast around an aetheryte
    private void DrawNames()
    {
        ImGui.BeginTooltip();
        var shown = Math.Min(hovered.Count, MaxNames);
        for (var i = 0; i < shown; i++)
        {
            var (player, kind, _) = hovered[i];
            Ui.ColoredText(ColourOf(kind), player.Name.TextValue);
            ImGui.SameLine();
            Ui.DimmedText(Player.WorldName(player) ?? "");
        }
        if (hovered.Count > shown) Ui.DimmedText($"and {hovered.Count - shown} more");

        var first = hovered[0].Player;
        var verb  = selection.PinnedId == first.GameObjectId ? "unlock" : "lock";
        Ui.DimmedText(hovered.Count > 1 ? $"Click to {verb} {first.Name.TextValue}" : $"Click to {verb}");
        ImGui.EndTooltip();
    }

    private Vector4 ColourOf(MapDotKind kind) => kind switch
    {
        MapDotKind.Targeting => config.NearbyMapColTargeting,
        MapDotKind.Friend    => config.NearbyColFriend,
        MapDotKind.Fc        => config.NearbyColLocalFc,
        _                    => config.NearbyMinimapColOther,
    };

    private int SizeOf(MapDotKind kind) => kind switch
    {
        MapDotKind.Targeting => config.NearbyMapSizeTargeting,
        MapDotKind.Friend    => config.NearbyMapSizeFriend,
        MapDotKind.Fc        => config.NearbyMapSizeFc,
        _                    => config.NearbyMapSizeOther,
    } ?? config.NearbyMinimapDotSize;

    // False while the minimap is hidden, or if a patch moved its nodes around
    private static unsafe bool TryGetMinimap(out Minimap view)
    {
        view = default;
        var addon = Addons.GetVisibleAddon(AddonNames.NaviMap);
        var agent = AgentMap.Instance();
        if (addon == null || agent == null) return false;

        var lockNode   = addon->GetNodeById(4);
        var rotateNode = addon->GetNodeById(8);
        var mapNode    = addon->GetNodeById(18);
        if (lockNode == null || rotateNode == null || mapNode == null) return false;

        var lockBox = (AtkComponentCheckBox*)lockNode->GetComponent();
        var map     = mapNode->GetComponent();
        if (lockBox == null || map == null) return false;
        var image = map->GetImageNodeById(6);
        if (image == null) return false;

        var scale     = addon->Scale;
        var zoneScale = agent->CurrentMapSizeFactor > 0 ? agent->CurrentMapSizeFactor / 100f : 1f;
        var half      = MapSize * scale / 2f;
        view = new Minimap(
            new Vector2(addon->X + half, addon->Y + half - CentreLift * scale) + ImGui.GetMainViewport().Pos,
            MapSize * scale * RadiusFactor,
            zoneScale * scale * image->ScaleX,
            lockBox->IsChecked ? 0f : rotateNode->Rotation); // checked = north stays up
        return true;
    }

    // False while the map is closed or showing somewhere you aren't
    private static unsafe bool TryGetBigMap(out BigMap view)
    {
        view = default;
        var addon = (AddonAreaMap*)Addons.GetVisibleAddon(AddonNames.AreaMap);
        var agent = AgentMap.Instance();
        if (addon == null || agent == null) return false;
        if (agent->SelectedMapId != agent->CurrentMapId || agent->SelectedMapSizeFactor <= 0) return false;

        var map = addon->ComponentMap;
        if (map == null || map->OwnerNode == null || !(map->MapScale > 0f)) return false;

        var node    = &map->OwnerNode->AtkResNode;
        var uiScale = new Vector2(node->Transform.M11, node->Transform.M22);
        var min     = ImGui.GetMainViewport().Pos + new Vector2(node->ScreenX, node->ScreenY);

        // The agent's offsets have the opposite sign of the ones in the Map sheet, because why not
        var zoneScale  = agent->SelectedMapSizeFactor / 100f;
        var zoneOffset = new Vector2(agent->SelectedOffsetX, agent->SelectedOffsetY) * zoneScale;
        var panned     = new Vector2(map->MapOffsetX, map->MapOffsetY);
        var middle     = new Vector2(map->MapWidth, map->MapHeight) / 2f;

        view = new BigMap(
            min + (middle - (zoneOffset + panned) * map->MapScale) * uiScale,
            uiScale * map->MapScale * zoneScale,
            min,
            min + new Vector2(node->Width, node->Height) * uiScale);
        return true;
    }
}
