using System.Numerics;
using Dalamud.Game.ClientState.Objects.Types;
using FFXIVClientStructs.FFXIV.Client.Game.Object;
using FFXIVClientStructs.FFXIV.Client.System.String;
using FFXIVClientStructs.FFXIV.Client.UI;
using FFXIVClientStructs.FFXIV.Client.UI.Agent;

namespace HoliestFluffiness;

// One-shot game actions triggered from plugin UI (map flag, examine, plate, tell)
internal static unsafe class GameActions
{
    // Places the default map flag in the current zone and opens the map on it. The default flag leaves
    // the map's own icons (FATEs, players) intact.
    internal static void FlagOnMap(Vector3 position)
    {
        var agent = AgentMap.Instance();
        if (agent == null) return;
        agent->SetFlagMapMarker(agent->CurrentTerritoryId, agent->CurrentMapId, position);
        agent->OpenMap(agent->CurrentMapId, agent->CurrentTerritoryId);
    }

    internal static void Examine(uint entityId)
    {
        var agent = AgentInspect.Instance();
        if (agent == null) return;
        agent->ExamineCharacter(entityId);
    }

    internal static void OpenAdventurePlate(IGameObject obj)
    {
        var agent = AgentCharaCard.Instance();
        if (agent == null) return;
        agent->OpenCharaCard((GameObject*)obj.Address);
    }

    // Puts "/tell name@world " in the chat box, ready to type
    internal static void StartTell(string name, string world)
    {
        var uiModule = UIModule.Instance();
        if (uiModule == null) return;
        // Native string, ours to free once the game has copied it into the chat box.
        var str = Utf8String.FromString($"/tell {name}@{world} ");
        uiModule->ProcessChatBoxEntry(str);
        str->Dtor(true);
    }
}
