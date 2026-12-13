using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using Dalamud.Bindings.ImGui;
using Dalamud.Interface.Utility.Raii;
using Dalamud.Game.ClientState.Conditions;
using Dalamud.Interface.Utility;
using Dalamud.Plugin.Services;
using Dalamud.Utility;
using HoliestFluffiness.Handlers;

namespace HoliestFluffiness.Windows;

public sealed class NearbyWindow : HfThemedWindow
{
    private readonly Configuration   config;
    private readonly NearbyHandler   handler;
    private readonly IObjectTable    objectTable;
    private readonly ITargetManager  targetManager;
    private readonly ICondition      condition;
    private readonly IGameGui        gameGui;
    private readonly IClientState    clientState;

    private readonly SearchBox search = new("nearbysearch");
    private bool   hoveredTargeterRow;
    private bool   hoveredNearbyRow;
    private bool   historyOpen;
    private ulong? pinnedNearbyId;
    private ulong? historyHoveredNearbyId;

    // Recomputed only when the underlying data or search text changes, not every frame
    private List<NearbyPlayer>? cachedNearbySource;
    private List<Targeter>?     cachedTargetersSource;
    private int                 cachedSearchVersion = -1;
    private HashSet<ulong>      cachedTargeterIds = [];
    private List<NearbyPlayer>  cachedSorted      = [];


    public NearbyWindow(
        Configuration config, NearbyHandler handler, IObjectTable objectTable,
        ITargetManager targetManager, ICondition condition, IGameGui gameGui, IClientState clientState)
        : base("Nearby Players##HFNearby")
    {
        this.config         = config;
        this.handler        = handler;
        this.objectTable    = objectTable;
        this.targetManager  = targetManager;
        this.condition      = condition;
        this.gameGui        = gameGui;
        this.clientState    = clientState;

        Size          = new Vector2(500, 430);
        SizeCondition = ImGuiCond.FirstUseEver;
    }


    // Runs every frame even while closed; shuts the window if it was left open going into PvP
    public override void PreOpenCheck()
    {
        if (IsOpen && clientState.IsPvP) IsOpen = false;
    }

    public override bool DrawConditions()
    {
        if (config.NearbyHideInCombat && condition[ConditionFlag.InCombat]) return false;
        if (config.NearbyHideInDuty && Conditions.IsBoundByDuty(condition)) return false;
        return true;
    }

    public override void Draw()
    {
        DrawNearbyTable();
        DrawFooter();

        if (historyOpen)
            DrawAttachedHistoryWindow();
    }

    public void DrawMarkers()
    {
        if (!config.NearbyMarkTargeting || !config.NearbyShowTargeters) return;
        if (clientState.IsPvP || condition[ConditionFlag.PvPDisplayActive]) return;

        var dl   = ImGui.GetBackgroundDrawList();
        var col  = ImGui.GetColorU32(config.NearbyMarkTargetingColour);
        var size = (float)config.NearbyMarkTargetingSize;

        foreach (var t in handler.CurrentTargeters)
        {
            var obj = objectTable.SearchById(t.GameObjectId);
            if (obj == null) continue;
            if (!gameGui.WorldToScreen(obj.Position, out var screen)) continue;

            dl.PushClipRect(ImGuiHelpers.MainViewport.Pos, ImGuiHelpers.MainViewport.Pos + ImGuiHelpers.MainViewport.Size, false);
            dl.AddCircleFilled(new Vector2(screen.X, screen.Y), size, col, 100);
            dl.PopClipRect();
        }
    }

    // ── Nearby table ──────────────────────────────────────────────────────────

    private void DrawNearbyTable()
    {
        var footerH = ImGui.GetStyle().ItemSpacing.Y + ImGui.GetFrameHeightWithSpacing() + 4f;
        var tableH  = ImGui.GetContentRegionAvail().Y - footerH;

        if (handler.NearbyPlayers.Count == 0)
        {
            DrawEmptyState(tableH);
            return;
        }

        var tableFlags = ImGuiTableFlags.ScrollY | ImGuiTableFlags.BordersInnerH |
                         ImGuiTableFlags.SizingStretchProp | ImGuiTableFlags.Hideable |
                         ImGuiTableFlags.Reorderable;

        if (!ImGui.BeginTable("##nearby", 5, tableFlags, new Vector2(0, tableH)))
            return;

        ImGui.TableSetupScrollFreeze(0, 1);
        ImGui.TableSetupColumn("Name",  ImGuiTableColumnFlags.WidthStretch | ImGuiTableColumnFlags.NoHide, 3f);
        ImGui.TableSetupColumn("Job",   ImGuiTableColumnFlags.WidthStretch, 1f);
        ImGui.TableSetupColumn("Lv",    ImGuiTableColumnFlags.WidthStretch, 0.6f);
        ImGui.TableSetupColumn("World", ImGuiTableColumnFlags.WidthStretch, 2f);
        ImGui.TableSetupColumn("FC",    ImGuiTableColumnFlags.WidthStretch, 1f);

        int leftmostIdx;
        using (Styles.TableHeader())
        {
            ImGui.TableNextRow(ImGuiTableRowFlags.Headers);

            leftmostIdx = ConfigTable.LeftmostVisibleColumn(5);

            ImGui.TableSetColumnIndex(0);
            if (leftmostIdx == 0) ImGui.SetCursorPosX(ImGui.GetCursorPosX() + 8f);
            ImGui.TableHeader("Name");
            ImGui.TableSetColumnIndex(1);
            if (leftmostIdx == 1) ImGui.SetCursorPosX(ImGui.GetCursorPosX() + 8f);
            ImGui.TableHeader("Job");
            ImGui.TableSetColumnIndex(2);
            if (leftmostIdx == 2) ImGui.SetCursorPosX(ImGui.GetCursorPosX() + 8f);
            ImGui.TableHeader("Lv");
            ImGui.TableSetColumnIndex(3);
            if (leftmostIdx == 3) ImGui.SetCursorPosX(ImGui.GetCursorPosX() + 8f);
            ImGui.TableHeader("World");
            ImGui.TableSetColumnIndex(4);
            if (leftmostIdx == 4) ImGui.SetCursorPosX(ImGui.GetCursorPosX() + 8f);
            ImGui.TableHeader("FC");
        }

        // The handler swaps these list references on update, so reference equality detects changes
        if (!ReferenceEquals(cachedNearbySource, handler.NearbyPlayers) ||
            !ReferenceEquals(cachedTargetersSource, handler.CurrentTargeters) ||
            cachedSearchVersion != search.Version)
        {
            cachedNearbySource    = handler.NearbyPlayers;
            cachedTargetersSource = handler.CurrentTargeters;
            cachedSearchVersion   = search.Version;
            cachedTargeterIds     = handler.CurrentTargeters.Select(t => t.GameObjectId).ToHashSet();

            IEnumerable<NearbyPlayer> source = search.IsEmpty
                ? handler.NearbyPlayers
                : handler.NearbyPlayers.Where(p =>
                    search.Matches(p.Name) || search.Matches(p.HomeWorld) ||
                    search.Matches(p.CompanyTag) || search.Matches(p.JobAbbr));

            // Targeters float to top; stable, so sort order is preserved within each group
            cachedSorted = source.OrderByDescending(p => cachedTargeterIds.Contains(p.GameObjectId)).ToList();
        }

        var targeterIds = cachedTargeterIds;
        var sorted      = cachedSorted;

        var prevHoveredNearby = hoveredNearbyRow;
        hoveredNearbyRow = false;

        foreach (var p in sorted)
        {
            ImGui.TableNextRow();
            ImGui.TableNextColumn();
            if (leftmostIdx == 0) ImGui.SetCursorPosX(ImGui.GetCursorPosX() + 8f);

            var isTargeter = targeterIds.Contains(p.GameObjectId);
            var isPinned   = pinnedNearbyId == p.GameObjectId;

            var isCrossHovered = !isPinned && historyHoveredNearbyId == p.GameObjectId;

            var col = p.IsParty     ? config.NearbyColParty
                    : p.IsFriend    ? config.NearbyColFriend
                    : p.IsLocalFc   ? config.NearbyColLocalFc
                    : Theme.ColWhite;

            // Selectable (not a hover-rect) spans every column, so it also blocks window-drag on the row
            bool clicked;
            using (ImRaii.PushColor(ImGuiCol.Header,        isPinned ? Theme.ColGoldMid : isCrossHovered ? Theme.ColGoldSub : Vector4.Zero).Push(ImGuiCol.HeaderHovered, isPinned ? Theme.ColGoldMid : Theme.ColGoldSub).Push(ImGuiCol.HeaderActive,  Theme.ColGoldMid).Push(ImGuiCol.Text,          col))
            {
                clicked = ImGui.Selectable(
                    $"{(isTargeter ? $"+ {p.Name}" : p.Name)}##row{p.GameObjectId}",
                    isPinned || isCrossHovered,
                    ImGuiSelectableFlags.SpanAllColumns);
            }

            var rowHovered = ImGui.IsItemHovered();

            if (clicked)
                pinnedNearbyId = isPinned ? null : p.GameObjectId;

            if (rowHovered && ImGui.IsMouseClicked(ImGuiMouseButton.Right))
                ImGui.OpenPopup($"##ctx{p.GameObjectId}");
            DrawContextMenu(p.Name, p.HomeWorld, p.GameObjectId, forTargeter: false);

            if (rowHovered)
            {
                hoveredNearbyRow = true;
                var focusObj = objectTable.SearchById(p.GameObjectId);
                if (focusObj != null) targetManager.FocusTarget = focusObj;
            }

            ImGui.TableNextColumn();
            if (leftmostIdx == 1) ImGui.SetCursorPosX(ImGui.GetCursorPosX() + 8f);
            if (config.NearbyColorJobs)
            {
                Ui.ColoredText(Theme.JobRoleColor(p.JobAbbr), p.JobAbbr);
            }
            else
                Ui.DimmedText(p.JobAbbr);

            ImGui.TableNextColumn();
            if (leftmostIdx == 2) ImGui.SetCursorPosX(ImGui.GetCursorPosX() + 8f);
            Ui.DimmedText(p.Level.ToString());

            ImGui.TableNextColumn();
            if (leftmostIdx == 3) ImGui.SetCursorPosX(ImGui.GetCursorPosX() + 8f);
            Ui.DimmedText(p.HomeWorld);

            ImGui.TableNextColumn();
            if (leftmostIdx == 4) ImGui.SetCursorPosX(ImGui.GetCursorPosX() + 8f);
            if (p.IsLocalFc)
            {
                Ui.ColoredText(config.NearbyColLocalFc, p.CompanyTag);
            }
            else
                Ui.DimmedText(p.CompanyTag);
        }

        if (!hoveredNearbyRow)
            ApplyPinnedOrClearFocus(prevHoveredNearby);

        ImGui.EndTable();
    }

    // Reserves the same height the table would have used, so the footer never shifts, then
    // centers the empty-state message in it like the game's own "No active FATEs" panel.
    private static void DrawEmptyState(float height)
    {
        ImGui.BeginChild("##nearbyempty", new Vector2(0, height));

        const string text = "No one nearby.";
        var avail = ImGui.GetContentRegionAvail();
        var size  = ImGui.CalcTextSize(text);
        ImGui.SetCursorPos(new Vector2(Math.Max(0, (avail.X - size.X) / 2f), Math.Max(0, (avail.Y - size.Y) / 2f)));
        Ui.DimmedText(text);

        ImGui.EndChild();
    }

    // ── Footer ────────────────────────────────────────────────────────────────

    private void DrawFooter()
    {
        const string historyLabel  = "Target History";
        const float  margin        = 24f;
        var showHistory = config.NearbyShowTargeters;

        if (!showHistory) historyOpen = false;

        var historyBtnW = showHistory ? ImGui.CalcTextSize(historyLabel).X + ImGui.GetStyle().FramePadding.X * 2 : 0f;
        var hasActive   = handler.CurrentTargeters.Count > 0;

        ImGui.SetCursorPosX(margin);
        search.Draw($"Search... ({handler.NearbyPlayers.Count} nearby)",
            margin + (showHistory ? historyBtnW + ImGui.GetStyle().ItemSpacing.X : 0f));

        if (showHistory)
        {
            ImGui.SameLine();

            var isActive = historyOpen || hasActive;
            using (isActive ? Styles.GoldButton() : Styles.GreyButton())
            using (ImRaii.PushStyle(ImGuiStyleVar.FrameRounding, 4f))
            {
                if (ImGui.Button(historyLabel))
                    ToggleHistory();
            }
        }
    }

    private void ToggleHistory() => historyOpen = !historyOpen;

    // Clears FocusTarget only on the hover->no-hover transition, so we don't fight a target set elsewhere
    private void ApplyPinnedOrClearFocus(bool wasHoveredLastCheck)
    {
        if (pinnedNearbyId is ulong pinId)
        {
            var pinObj = objectTable.SearchById(pinId);
            if (pinObj != null)
                targetManager.FocusTarget = pinObj;
            else
                pinnedNearbyId = null;
        }
        else if (wasHoveredLastCheck)
        {
            targetManager.FocusTarget = null;
        }
    }

    // ── Attached history window ───────────────────────────────────────────────

    private void DrawAttachedHistoryWindow() => Widgets.AttachedPanel("##nearbyhistorypanel", 275, DrawHistoryPanel);

    // ── History panel content ─────────────────────────────────────────────────

    private void DrawHistoryPanel()
    {
        Ui.GoldText("Target History");
        ImGui.Separator();
        ImGui.Spacing();

        var current  = handler.CurrentTargeters;
        var previous = handler.PreviousTargeters;

        var btnH     = ImGui.GetStyle().ItemSpacing.Y + ImGui.GetFrameHeightWithSpacing();
        var scrollH  = ImGui.GetContentRegionAvail().Y - btnH;

        ImGui.BeginChild("##historyscroll", new Vector2(0, scrollH));

        var prevHovered        = hoveredTargeterRow;
        hoveredTargeterRow     = false;
        historyHoveredNearbyId = null;

        if (current.Count == 0 && previous.Count == 0)
        {
            Ui.DimmedText("No one is targeting you.");
        }
        else
        {
            if (current.Count > 0)
            {
                Ui.GoldText("Currently targeting you");
                ImGui.Separator();
                foreach (var t in current)
                    DrawTargeterRow(t, false);
            }

            if (previous.Count > 0)
            {
                if (current.Count > 0) ImGui.Spacing();
                Ui.DimmedText("Previously");
                ImGui.Separator();
                foreach (var t in previous)
                    DrawTargeterRow(t, true);
            }
        }

        if (!hoveredTargeterRow)
            ApplyPinnedOrClearFocus(prevHovered);

        ImGui.EndChild();

        var clearW = ImGui.CalcTextSize("Clear history").X + ImGui.GetStyle().FramePadding.X * 2 + 16;
        ImGui.SetCursorPosX((ImGui.GetContentRegionAvail().X - clearW) * 0.5f);
        using (ImRaii.PushColor(ImGuiCol.Button,        Theme.ColGoldSub).Push(ImGuiCol.ButtonHovered, Theme.ColGoldMid).Push(ImGuiCol.ButtonActive,  Theme.ColGold).Push(ImGuiCol.Text,          Theme.ColGold))
        {
            if (ImGui.Button("Clear history##histclear", new Vector2(clearW, 0)))
                handler.ClearTargeterHistory();
        }
    }

    private void DrawTargeterRow(Targeter t, bool isHistory)
    {
        var timeStr = TextFormat.Ago(DateTime.Now - t.When);

        Ui.ColoredText(isHistory ? Theme.ColOrange with { W = 0.4f } : Theme.ColOrange, $"{t.Name} @ {t.HomeWorld}");
        if (ImGui.IsItemClicked(ImGuiMouseButton.Right))
            ImGui.OpenPopup($"##ctx{t.GameObjectId}");

        // Only mirrors the nearby-row pin/highlight when this person is actually in range.
        var isInNearby = handler.NearbyPlayers.Any(p => p.GameObjectId == t.GameObjectId);
        if (isInNearby && ImGui.IsItemClicked(ImGuiMouseButton.Left))
            pinnedNearbyId = pinnedNearbyId == t.GameObjectId ? null : t.GameObjectId;

        var timeW  = ImGui.CalcTextSize(timeStr).X;
        var rightX = ImGui.GetWindowPos().X + ImGui.GetWindowSize().X - ImGui.GetStyle().WindowPadding.X - timeW;
        ImGui.GetWindowDrawList().AddText(
            new Vector2(rightX, ImGui.GetItemRectMin().Y),
            ImGui.GetColorU32(Theme.ColWhiteDim), timeStr);

        if (ImGui.IsItemHovered())
        {
            hoveredTargeterRow = true;
            if (isInNearby) historyHoveredNearbyId = t.GameObjectId;
            var obj = objectTable.SearchById(t.GameObjectId);
            if (obj != null) targetManager.FocusTarget = obj;
        }

        DrawContextMenu(t.Name, t.HomeWorld, t.GameObjectId, forTargeter: true);
    }

    // ── Context menu ──────────────────────────────────────────────────────────

    private void DrawContextMenu(string name, string world, ulong gameObjectId, bool forTargeter)
    {
        if (!Widgets.BeginContextMenu($"##ctx{gameObjectId}", $"{name} @ {world}")) return;

        var obj = objectTable.SearchById(gameObjectId);

        if (!forTargeter)
        {
            if (ImGui.MenuItem("Examine") && obj != null)
                GameActions.Examine(obj.EntityId);

            if (ImGui.MenuItem("View Adventure Plate") && obj != null)
                GameActions.OpenAdventurePlate(obj);
        }

        if (ImGui.MenuItem("Target") && obj != null)
            targetManager.Target = obj;

        if (ImGui.MenuItem("Send Tell"))
            GameActions.StartTell(name, world);

        if (!forTargeter)
        {
            if (ImGui.MenuItem("Invite to Party") && obj != null)
                GameCommands.ExecuteOnTarget(targetManager, obj, "/partycmd add <t>");

            if (ImGui.MenuItem("Add to Blacklist") && obj != null)
                GameCommands.ExecuteOnTarget(targetManager, obj, "/blacklist add <t>");

            if (ImGui.MenuItem("Find on Map") && obj != null)
                GameActions.FlagOnMap(obj.Position);
        }

        if (ImGui.MenuItem("Search on Lodestone"))
            Util.OpenLink($"https://na.finalfantasyxiv.com/lodestone/character/?q={Uri.EscapeDataString(name)}&worldname={Uri.EscapeDataString(world)}");

        ImGui.EndPopup();
    }
}
