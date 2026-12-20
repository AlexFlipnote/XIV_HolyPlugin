using System;
using System.Collections.Generic;
using System.Numerics;
using Dalamud.Bindings.ImGui;
using FFXIVClientStructs.FFXIV.Client.UI;
using FFXIVClientStructs.FFXIV.Component.GUI;

namespace HoliestFluffiness;

// Reading and driving game UI addons
internal static class Addons
{
    internal static unsafe Vector2 GetNodePosition(AtkResNode* node)
    {
        var pos = new Vector2(node->X, node->Y);
        var par = node->ParentNode;
        while (par != null)
        {
            pos *= new Vector2(par->ScaleX, par->ScaleY);
            pos += new Vector2(par->X,      par->Y);
            par  = par->ParentNode;
        }
        return pos;
    }

    // Any string-carrying value (String, ManagedString, ConstString); empty for everything else
    internal static unsafe string ReadAtkString(AtkValue* value)
    {
        if (value == null) return string.Empty;
        var kind = value->Type & AtkValueType.TypeMask;
        if (kind is not (AtkValueType.String or AtkValueType.ConstString)) return string.Empty;
        return value->String.ToString(); // CStringPointer.ToString() handles null safely
    }

    internal static unsafe string ReadAtkString(AtkUnitBase* addon, int index) =>
        index < addon->AtkValuesCount ? ReadAtkString(&addon->AtkValues[index]) : string.Empty;

    // Int or UInt value at index, null when out of range or another type
    internal static unsafe long? ReadAtkNumber(AtkUnitBase* addon, int index)
    {
        if (index >= addon->AtkValuesCount) return null;
        var value = addon->AtkValues[index];
        return value.Type switch
        {
            AtkValueType.Int  => value.Int,
            AtkValueType.UInt => value.UInt,
            _                 => null,
        };
    }

    // Places the next ImGui window flush against the addon window's right edge, matching its height.
    // False (nothing placed) while the addon has no window node.
    internal static unsafe bool DockNextWindowRightOf(AtkUnitBase* addon, float width)
    {
        if (addon == null || addon->WindowNode == null) return false;
        var win     = &addon->WindowNode->AtkResNode;
        var topLeft = GetNodePosition(win);
        ImGui.SetNextWindowPos(new Vector2(topLeft.X + win->Width * addon->Scale, topLeft.Y), ImGuiCond.Always);
        ImGui.SetNextWindowSize(new Vector2(width, win->Height * addon->Scale), ImGuiCond.Always);
        return true;
    }

    // An addon callback carrying one or two ints, the shape most menus and lists answer to
    internal static unsafe void FireIntCallback(AtkUnitBase* addon, int a)
    {
        var value = new AtkValue { Type = AtkValueType.Int, Int = a };
        addon->FireCallback(1, &value, true);
    }

    internal static unsafe void FireIntCallback(AtkUnitBase* addon, int a, int b)
    {
        Span<AtkValue> values = stackalloc AtkValue[2];
        values[0] = new AtkValue { Type = AtkValueType.Int, Int = a };
        values[1] = new AtkValue { Type = AtkValueType.Int, Int = b };
        fixed (AtkValue* ptr = values)
            addon->FireCallback(2, ptr, true);
    }

    // Screen rect of one party list row, inset to sit inside the game's own row highlight.
    // Rounding is already scaled. False when that row has no glow node to measure.
    internal static unsafe bool TryGetPartyRowRect(AddonPartyList* party, int index,
        out Vector2 min, out Vector2 max, out float rounding, out float scale)
    {
        min = max = default;
        scale    = party->Scale;
        rounding = 10f * scale;
        var glow = (AtkResNode*)party->PartyMembers[index].TargetGlow;
        if (glow == null) return false;
        min = GetNodePosition(glow) + new Vector2(5f, 5f) * scale + ImGui.GetMainViewport().Pos;
        max = min + (new Vector2(glow->Width, glow->Height) - new Vector2(8f, 10f)) * scale;
        return true;
    }

    // The named addon whether shown or not, or null when it isn't loaded. Same lookup IGameGui does,
    // without needing the service, and safe before the stage exists.
    internal static unsafe AtkUnitBase* GetAddon(string name)
    {
        var stage = AtkStage.Instance();
        if (stage == null || stage->RaptureAtkUnitManager == null) return null;
        return stage->RaptureAtkUnitManager->GetAddonByName(name);
    }

    internal static unsafe T* GetAddon<T>(string name) where T : unmanaged => (T*)GetAddon(name);

    // The named addon, or null when it is missing or not actually on screen
    internal static unsafe AtkUnitBase* GetVisibleAddon(string name)
    {
        var addon = GetAddon(name);
        return addon != null && IsAddonVisible(addon) ? addon : null;
    }

    // Pointer-free checks, usable from safe code such as framework-thread lambdas
    internal static unsafe bool IsAddonVisible(string name) => GetVisibleAddon(name) != null;

    internal static unsafe bool IsAddonReady(string name)
    {
        var addon = GetAddon(name);
        return addon != null && addon->IsReady;
    }

    internal static unsafe bool IsAddonVisible(AtkUnitBase* addon)
    {
        if (!addon->IsVisible || addon->RootNode is null || !addon->RootNode->IsVisible()) return false;
        if ((addon->VisibilityFlags & 5) is not 0) return false;
        return true;
    }

    // Whether a visible game window other than `ignore` covers any of this screen rect. Read from the windows' own nodes,
    // since the game's hover state stops updating while an ImGui window holds the mouse.
    internal static unsafe bool IsGameUiOver(Vector2 screenMin, Vector2 screenMax, AtkUnitBase* ignore)
    {
        var stage = AtkStage.Instance();
        if (stage == null || stage->RaptureAtkUnitManager == null) return false;
        var viewport = ImGui.GetMainViewport().Pos;
        var rectMin  = screenMin - viewport;
        var rectMax  = screenMax - viewport;
        ref var list = ref stage->RaptureAtkUnitManager->AtkUnitManager.AllLoadedUnitsList;
        for (var i = 0; i < list.Count; i++)
        {
            var addon = list.Entries[i].Value;
            if (addon == null || addon == ignore || !IsAddonVisible(addon)) continue;
            if (HasInputAreaOver(addon, rectMin, rectMax)) return true;
        }
        return false;
    }

    // Collision nodes in the addon's own tree, and window frames, which keep their collision inside the window
    // component; the component node itself is measured, since its position resolves through the addon
    private static unsafe bool HasInputAreaOver(AtkUnitBase* addon, Vector2 rectMin, Vector2 rectMax)
    {
        for (var i = 0; i < addon->UldManager.NodeListCount; i++)
        {
            var node = addon->UldManager.NodeList[i];
            if (node == null) continue;
            var isArea = node->Type == NodeType.Collision;
            if (!isArea && (int)node->Type >= 1000)
            {
                var component = ((AtkComponentNode*)node)->Component;
                isArea = component != null && component->GetComponentType() == ComponentType.Window;
            }
            if (!isArea) continue;

            var min = GetNodePosition(node);
            var max = min + new Vector2(node->Width, node->Height) * addon->Scale;
            if (min.X < rectMax.X && min.Y < rectMax.Y && max.X > rectMin.X && max.Y > rectMin.Y && IsNodeShown(node))
                return true;
        }
        return false;
    }

    private static unsafe bool IsNodeShown(AtkResNode* node)
    {
        for (var current = node; current != null; current = current->ParentNode)
            if (!current->IsVisible()) return false;
        return true;
    }

    // Choice popups are SelectIconString when any entry has an icon (e.g. a city aetheryte menu),
    // else SelectString; same PopupMenu at different offsets. EntryCount > 0 marks the open one,
    // since IsAddonVisible is unreliable for these.
    internal static unsafe bool TryGetOpenSelectMenu(out AtkUnitBase* addon, out List<string> entries)
    {
        var selectString = GetAddon<AddonSelectString>(AddonNames.SelectString);
        if (selectString != null && selectString->PopupMenu.PopupMenu.EntryCount > 0)
        {
            addon   = (AtkUnitBase*)selectString;
            entries = ReadPopupEntries(&selectString->PopupMenu.PopupMenu);
            return true;
        }

        var selectIconString = GetAddon<AddonSelectIconString>(AddonNames.SelectIconString);
        if (selectIconString != null && selectIconString->PopupMenu.PopupMenu.EntryCount > 0)
        {
            addon   = (AtkUnitBase*)selectIconString;
            entries = ReadPopupEntries(&selectIconString->PopupMenu.PopupMenu);
            return true;
        }

        addon   = null;
        entries = [];
        return false;
    }

    private static unsafe List<string> ReadPopupEntries(PopupMenu* popup)
    {
        var list = new List<string>();
        for (var i = 0; i < popup->EntryCount; i++)
        {
            var ptr = popup->EntryNames[i];
            if (!ptr.HasValue) continue;
            list.Add(ptr.ToString());
        }
        return list;
    }

    // Same synthetic click as ECommons' ClickAddonButton: replays the button's registered event
    internal static unsafe void ClickButton(AtkUnitBase* addon, AtkComponentButton* button)
    {
        var res = &button->AtkComponentBase.OwnerNode->AtkResNode;
        var evt = res->AtkEventManager.Event;
        if (evt == null) return;
        addon->ReceiveEvent(evt->State.EventType, (int)evt->Param, evt, null);
    }

    // Advances a Talk dialog: the same mouse down, click, mouse up events as ECommons' AddonMaster.Talk
    internal static unsafe void ClickTalk(AtkUnitBase* talk)
    {
        var evt = stackalloc AtkEvent[1];
        evt->Listener = (AtkEventListener*)talk;
        evt->Target   = &AtkStage.Instance()->AtkEventTarget;
        evt->State    = new AtkEventState { StateFlags = (AtkEventStateFlags)132 };
        var data = stackalloc AtkEventData[1];
        *data = default;
        talk->ReceiveEvent(AtkEventType.MouseDown, 0, evt, data);
        talk->ReceiveEvent(AtkEventType.MouseClick, 0, evt, data);
        talk->ReceiveEvent(AtkEventType.MouseUp, 0, evt, data);
    }

    // The first top-level component of that type whose label contains the text (any label when text is
    // null), for addons without a ClientStructs layout. Checkboxes are buttons underneath, so both fit.
    internal static unsafe AtkComponentButton* FindButton(AtkUnitBase* addon, ComponentType type, string? text = null)
    {
        for (var i = 0; i < addon->UldManager.NodeListCount; i++)
        {
            var node = addon->UldManager.NodeList[i];
            if (node == null || (int)node->Type < 1000) continue;
            var component = ((AtkComponentNode*)node)->Component;
            if (component == null || component->GetComponentType() != type) continue;

            var button = (AtkComponentButton*)component;
            if (text == null) return button;
            var label = button->ButtonTextNode == null ? "" : button->ButtonTextNode->NodeText.ToString();
            if (label.Contains(text, StringComparison.OrdinalIgnoreCase)) return button;
        }
        return null;
    }

    // Every top-level button label with its type and enabled state, for debug logs when a lookup misses
    internal static unsafe string DescribeButtons(AtkUnitBase* addon)
    {
        var parts = new List<string>();
        for (var i = 0; i < addon->UldManager.NodeListCount; i++)
        {
            var node = addon->UldManager.NodeList[i];
            if (node == null || (int)node->Type < 1000) continue;
            var component = ((AtkComponentNode*)node)->Component;
            if (component == null) continue;
            var type = component->GetComponentType();
            if (type is not (ComponentType.Button or ComponentType.CheckBox)) continue;
            var button = (AtkComponentButton*)component;
            var label  = button->ButtonTextNode == null ? "" : button->ButtonTextNode->NodeText.ToString();
            parts.Add($"{type}#{node->NodeId}'{label}'{(button->IsEnabled ? "" : "(off)")}");
        }
        return string.Join(", ", parts);
    }
}
