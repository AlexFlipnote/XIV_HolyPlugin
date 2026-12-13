using FFXIVClientStructs.FFXIV.Client.UI.Agent;

namespace HoliestFluffiness;

// Party list rows as the HUD orders them (row 0 is the top of the party list)
internal static unsafe class PartyHud
{
    internal static bool IsValidEntity(uint entityId) => entityId is not (0 or GameConstants.InvalidEntityId);

    // Row (0-7) holding this member, or -1. A content id match wins when one is given.
    internal static int FindSlot(uint entityId, ulong contentId = 0)
    {
        var hud = AgentHUD.Instance();
        if (hud == null) return -1;
        for (var i = 0; i < GameConstants.PartySize; i++)
        {
            ref var m = ref hud->PartyMembers[i];
            if (contentId != 0 && m.ContentId == contentId) return i;
            if (IsValidEntity(entityId) && m.EntityId == entityId) return i;
        }
        return -1;
    }
}
