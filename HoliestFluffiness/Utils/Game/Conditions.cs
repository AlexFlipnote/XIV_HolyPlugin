using Dalamud.Game.ClientState.Conditions;
using Dalamud.Plugin.Services;

namespace HoliestFluffiness;

// Grouped condition flags
internal static class Conditions
{
    // Loading screen or zone transition
    internal static bool IsBetweenAreas(ICondition condition) =>
        condition[ConditionFlag.BetweenAreas] || condition[ConditionFlag.BetweenAreas51];

    // Inside any instanced duty
    internal static bool IsBoundByDuty(ICondition condition) =>
        condition[ConditionFlag.BoundByDuty] || condition[ConditionFlag.BoundByDuty56] || condition[ConditionFlag.BoundByDuty95];
}
