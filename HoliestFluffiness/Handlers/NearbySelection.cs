using Dalamud.Game.ClientState.Objects.Types;
using Dalamud.Plugin.Services;

namespace HoliestFluffiness.Handlers;

// Who is hovered or locked, shared by the Nearby window and the map dots. That person becomes the focus target,
// and whoever you had focused before comes back after. Unlocking clears the focus instead.
public sealed class NearbySelection(IObjectTable objectTable, ITargetManager targetManager)
{
    private ulong? nextHovered;
    private bool   inUse;
    private bool   controlling;
    private ulong? previousFocus;
    private ulong? justUnlocked;

    // From the last frame, so it doesn't matter who draws first
    public ulong? HoveredId { get; private set; }
    public ulong? PinnedId  { get; private set; }

    public void Hover(ulong id) => nextHovered = id;

    public void TogglePin(ulong id)
    {
        var unlocking = PinnedId == id;
        PinnedId      = unlocking ? null : id;
        justUnlocked  = unlocking ? id : null;
        if (unlocking) previousFocus = null;
    }

    // Call while the list or the dots are showing. A lock waits while neither is, as there'd be no way to undo it
    public void KeepAlive() => inUse = true;

    // Once per frame, after everything has drawn
    public void Apply()
    {
        HoveredId   = nextHovered;
        nextHovered = null;
        var active  = inUse;
        inUse       = false;
        if (!active && PinnedId != null) return;

        if (active && PinnedId is { } pin && objectTable.SearchById(pin) == null) PinnedId = null; // they left

        // The mouse is still on them after the click, which would focus them right back
        if (HoveredId != justUnlocked) justUnlocked = null;

        var wanted = justUnlocked == null && (HoveredId ?? PinnedId) is { } id ? objectTable.SearchById(id) : null;
        if (wanted != null)
            Take(wanted);
        else if (controlling)
            GiveBack();
    }

    private void Take(IGameObject target)
    {
        if (!controlling)
        {
            previousFocus = targetManager.FocusTarget?.GameObjectId;
            controlling   = true;
        }
        if (targetManager.FocusTarget?.GameObjectId != target.GameObjectId)
            targetManager.FocusTarget = target;
    }

    private void GiveBack()
    {
        targetManager.FocusTarget = previousFocus is { } id ? objectTable.SearchById(id) : null;
        previousFocus = null;
        controlling   = false;
    }
}
