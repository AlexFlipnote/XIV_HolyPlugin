using System;
using System.Collections.Generic;
using System.Numerics;
using Dalamud.Bindings.ImGui;
using Dalamud.Interface.Utility.Raii;
using Dalamud.Interface.ImGuiFileDialog;
using Dalamud.Interface.ManagedFontAtlas;
using Dalamud.Interface.Windowing;
using Dalamud.Plugin;
using Dalamud.Plugin.Services;
using HoliestFluffiness.Handlers;

namespace HoliestFluffiness.Windows;

public partial class ConfigWindow : HfWindow, IDisposable
{
    private readonly Configuration configuration;
    private readonly LoginInfoHandler loginInfoHandler;
    private readonly AccessoryHandler accessoryHandler;
    private readonly RepairHandler repairHandler;
    private readonly NoKillHandler noKillHandler;
    private readonly PhysicsHandler physicsHandler;
    private readonly AntiAfkHandler antiAfkHandler;
    private readonly FastMouseClickFixHandler fastMouseClickFixHandler;
    private readonly ReadyCheckHandler readyCheckHandler;
    private readonly FoodCheckHandler? foodCheckHandler;
    private readonly IObjectTable objectTable;
    private readonly CharacterDb characterDb;
    private readonly IDalamudPluginInterface pluginInterface;
    private readonly IClientState clientState;
    private readonly Action<string, string> onSwitchCharacter;
    private readonly Action<CharacterRecord, HousingBidRecord> onGoToBid;
    private readonly Action<AddressRecord> onTravelToAddress;
    private readonly Action onClientSettingsChanged;
    private readonly FileDialogManager fileDialogManager = new() { AddedWindowFlags = ImGuiWindowFlags.NoCollapse };

    private readonly IFontHandle? titleFont;

    private ConfigSection selectedSection;
    private ConfigSection currentDrawSection;
    private string searchQuery = "";
    private bool searchModeActive;
    private string cachedSearchQuery = "\0"; // sentinel, never a real trimmed query, forces first compute
    private int cachedSearchVersion = -1;
    private bool cachedSearchDbEnabled;
    private bool cachedSearchAddrEnabled;
    private List<SettingEntry> cachedSearchMatches = [];
    private int searchBoxGeneration;
    private string? pendingJumpKey;
    private int pendingJumpFramesLeft;
    private string? flashKey;
    private double flashEndTime;
    private const double FlashSeconds = 1.2; // how long a search-jump highlight stays lit

    public ConfigWindow(ConfigWindowContext ctx)
        : base($"The Holiest Fluffiness##Config")
    {
        configuration = ctx.Configuration;
        characterDb = ctx.CharacterDb;
        pluginInterface = ctx.PluginInterface;
        clientState = ctx.ClientState;
        objectTable = ctx.ObjectTable;
        titleFont = ctx.TitleFont;
        loginInfoHandler = ctx.LoginInfoHandler;
        accessoryHandler = ctx.AccessoryHandler;
        repairHandler = ctx.RepairHandler;
        noKillHandler = ctx.NoKillHandler;
        physicsHandler = ctx.PhysicsHandler;
        antiAfkHandler = ctx.AntiAfkHandler;
        fastMouseClickFixHandler = ctx.FastMouseClickFixHandler;
        readyCheckHandler = ctx.ReadyCheckHandler;
        foodCheckHandler = ctx.FoodCheckHandler;
        clientTweaksHandler = ctx.ClientTweaksHandler;
        renderingHandler = ctx.RenderingHandler;
        mediaHandler = ctx.MediaHandler;
        houseReminderHandler = ctx.HouseReminderHandler;
        combatHitHandler = ctx.CombatHitHandler;
        raiseCleanseOverlay = ctx.RaiseCleanseOverlay;
        hideMpBarsHandler = ctx.HideMpBarsHandler;
        actionFadeHandler = ctx.ActionFadeHandler;
        locationDtrHandler = ctx.LocationDtrHandler;
        pvpKillHandler = ctx.PvpKillHandler;
        lotteryCollect = ctx.LotteryCollectHandler;
        switchBusyReason = ctx.SwitchBusyReason;
        onSwitchCharacter = ctx.OnSwitchCharacter;
        onGoToBid = ctx.OnGoToBid;
        onTravelToAddress = ctx.OnTravelToAddress;
        onClientSettingsChanged = ctx.OnClientSettingsChanged;
        onTestDoorbell = ctx.OnTestDoorbell;
        selectedSection = (ConfigSection)configuration.LastSelectedSection;
        if (IsSectionHidden(selectedSection))
            selectedSection = ConfigSection.Database;

        SizeConstraints = new WindowSizeConstraints
        {
            MinimumSize = new Vector2(480, 250),
            MaximumSize = new Vector2(float.MaxValue, float.MaxValue),
        };

        Size          = new Vector2(600, 420);
        SizeCondition = ImGuiCond.FirstUseEver;
    }


    public void NavigateTo(ConfigSection section)
    {
        if (IsSectionHidden(section))
            section = ConfigSection.Database;

        selectedSection = section;
        configuration.LastSelectedSection = (int)section;
        configuration.Save();
        if (section == ConfigSection.Characters) LoadCharacters();
        if (section == ConfigSection.Bids) LoadBids();
        if (section == ConfigSection.Addresses) LoadAddresses();
    }

    // Sections that only exist in the sidebar while the character database is on
    private static bool IsDbOnlySection(ConfigSection section) =>
        section is ConfigSection.Characters or ConfigSection.Bids or ConfigSection.Addresses;

    private bool IsSectionHidden(ConfigSection section) =>
        (IsDbOnlySection(section) && !configuration.CharactersDbEnabled) ||
        (section == ConfigSection.Addresses && !configuration.AddressesEnabled);

    // A null key just opens the section, which is what whole-section search results do
    private void JumpTo(ConfigSection section, string? key)
    {
        NavigateTo(section);
        pendingJumpKey = key;
        pendingJumpFramesLeft = key != null ? 3 : 0;
        flashKey = key;
        flashEndTime = ImGui.GetTime() + FlashSeconds;
        ExitSearchMode();
    }

    // Search mode is only cleared here, never by focus loss: a result-row click drops the input's
    // focus on the same frame. Bumping searchBoxGeneration makes ImGui drop keyboard focus too.
    private void ExitSearchMode()
    {
        searchQuery = "";
        searchModeActive = false;
        searchBoxGeneration++;
    }

    protected override void BeforeBegin()
    {
        SizeConstraints = IsDbOnlySection(selectedSection)
            ? new WindowSizeConstraints { MinimumSize = new Vector2(700, 380), MaximumSize = new Vector2(float.MaxValue, float.MaxValue) }
            : new WindowSizeConstraints { MinimumSize = new Vector2(480, 250), MaximumSize = new Vector2(float.MaxValue, float.MaxValue) };
    }

    private protected override UiScope PushFrameStyle() => GlobalStyle().PushStyle(ImGuiStyleVar.WindowPadding, Vector2.Zero);

    // Drawn after the config window's style stack is popped, or the dialog inherits its transparent WindowBg
    protected override void AfterEnd()
    {
        fileDialogManager.Draw();
    }

    public override void Draw()
    {
        if (!searchIndexWarmed)
        {
            WarmSearchIndex();
            searchIndexWarmed = true;
        }

        var avail = ImGui.GetContentRegionAvail();
        const float sidebarWidth = 180f;

        DrawSidebar(sidebarWidth, avail.Y);
        ImGui.SameLine(0, 0);
        DrawMain(avail.Y);

        DrawResizeGrip();
    }

    // Draws every section once into a hidden child so every Anchor call registers into SearchIndex
    // before the user opens a tab. Runs once per session.
    private static bool searchIndexWarmed;

    private void WarmSearchIndex()
    {
        var savedSection = currentDrawSection;

        ImGui.SetCursorPos(Vector2.Zero);
        using (ImRaii.PushStyle(ImGuiStyleVar.Alpha, 0f))
        {
            // Needs a real size: a zero-area child gets SkipItems'd and nothing inside registers
            ImGui.BeginChild("##searchwarmup", ImGui.GetContentRegionAvail(), false,
                ImGuiWindowFlags.NoInputs | ImGuiWindowFlags.NoScrollbar | ImGuiWindowFlags.NoScrollWithMouse | ImGuiWindowFlags.NoNav);

            foreach (var section in new[]
                     {
                         ConfigSection.Client, ConfigSection.Login, ConfigSection.Indicators,
                         ConfigSection.Social, ConfigSection.Database,
                     })
            {
                currentDrawSection = section;
                switch (section)
                {
                    case ConfigSection.Client:     DrawClientSection();     break;
                    case ConfigSection.Login:      DrawLoginSection();      break;
                    case ConfigSection.Indicators: DrawIndicatorsSection(); break;
                    case ConfigSection.Social:     DrawSocialSection();     break;
                    case ConfigSection.Database:   DrawDatabaseSection();   break;
                }
            }

            ImGui.EndChild();
        }

        currentDrawSection = savedSection;
    }

    // Also called on plugin unload: closing the window is not the only way these must stop, and a bulk
    // update left running would keep switching characters for a plugin that no longer exists
    internal void CancelTasks()
    {
        testAllCts?.Cancel();
        accessoryCts?.Cancel();
        bulkUpdateCts?.Cancel();
    }

    // Plugin unload only; tasks already hold their tokens, so disposing the sources is safe
    public void Dispose()
    {
        Async.CancelAndDispose(ref testAllCts);
        Async.CancelAndDispose(ref accessoryCts);
        Async.CancelAndDispose(ref bulkUpdateCts);
    }

    public override void OnClose()
    {
        CancelTasks();
        repairHandler.TestPct = null;
        foodCheckHandler?.Invalidate();
    }

    // Reopening on a persisted data-table section never calls NavigateTo, so refresh here
    public override void OnOpen()
    {
        if (selectedSection == ConfigSection.Characters) LoadCharacters();
        if (selectedSection == ConfigSection.Bids) LoadBids();
        if (selectedSection == ConfigSection.Addresses) LoadAddresses();
    }

    // ── Sidebar ───────────────────────────────────────────────────────────────

    private void DrawSidebar(float width, float height)
    {
        using (PanelColors(Theme.ColPrimary))
        using (ImRaii.PushStyle(ImGuiStyleVar.WindowPadding, new Vector2(6, 6)))
        {
            ImGui.BeginChild("##sidebar", new Vector2(width, height), false);

            ImGui.Dummy(new Vector2(0, 4));
            DrawSearchBox();

            SidebarItem("Client", ConfigSection.Client);
            SidebarItem("Login", ConfigSection.Login);
            SidebarItem("Indicators", ConfigSection.Indicators);
            SidebarItem("Social", ConfigSection.Social);

            if (configuration.CharactersDbEnabled)
            {
                ImGui.Dummy(new Vector2(0, 4));
                SidebarSeparator();
                SidebarItem("Database", ConfigSection.Database);
                if (SidebarItem("Characters", ConfigSection.Characters))
                    LoadCharacters();
                if (SidebarItem("House bids", ConfigSection.Bids))
                    LoadBids();
                if (configuration.AddressesEnabled && SidebarItem("Addresses", ConfigSection.Addresses))
                    LoadAddresses();
            } else
            {
                // With the DB off there is no separator, just the toggle
                SidebarItem("Database", ConfigSection.Database);
            }

            ImGui.Dummy(new Vector2(0, 4));
            SidebarSeparator();
            SidebarItem("About", ConfigSection.About);

            ImGui.EndChild();
        }
    }

    // Faded panel background and gold scrollbar for the sidebar and main panes; nothing with the custom theme off
    private static ImRaii.ColorDisposable PanelColors(Vector4 background)
    {
        var custom = Theme.UseCustom;
        return ImRaii.PushColor(ImGuiCol.ChildBg, Theme.Fade(background), custom)
            .Push(ImGuiCol.ScrollbarBg,          Theme.Fade(Theme.ColHighlight), custom)
            .Push(ImGuiCol.ScrollbarGrab,        Theme.ColGoldSub,               custom)
            .Push(ImGuiCol.ScrollbarGrabHovered, Theme.ColGoldMid,               custom)
            .Push(ImGuiCol.ScrollbarGrabActive,  Theme.ColGold,                  custom);
    }

    private void SidebarSeparator()
    {
        if (Theme.UseCustom)
        {
            var x     = ImGui.GetCursorScreenPos().X + 8f;
            var y     = ImGui.GetCursorScreenPos().Y;
            var width = ImGui.GetContentRegionAvail().X - 16f;
            ImGui.GetWindowDrawList().AddLine(new Vector2(x, y), new Vector2(x + width, y), ImGui.GetColorU32(Theme.ColGoldMid), 1f);
        }
        ImGui.Dummy(new Vector2(0, 4));
    }

    private void DrawSearchBox()
    {
        ImGui.SetCursorPosX(ImGui.GetCursorPosX() + 6f);
        ImGui.SetNextItemWidth(ImGui.GetContentRegionAvail().X - 6f);
        using (InputStyle())
        {
            ImGui.InputTextWithHint($"##settingssearch{searchBoxGeneration}", "Search settings...", ref searchQuery, 64);
            if (ImGui.IsItemHovered())
                Ui.Tooltip("Searches section names, group headers, and individual settings.");
            // Only latches search mode on; ExitSearchMode is the only thing that turns it off
            if (ImGui.IsItemActive() || ImGui.IsItemFocused())
                searchModeActive = true;
        }
    }

    private bool SidebarItem(string label, ConfigSection index)
    {
        bool active = selectedSection == index;

        Vector4 button, hovered, pressed, text;
        if (!Theme.UseCustom)
        {
            // Default theme marks the selected row with the user's own Header accent, never gold
            var styleCols = ImGui.GetStyle().Colors;
            (button, hovered, pressed, text) = (active ? styleCols[(int)ImGuiCol.Header] : Vector4.Zero,
                styleCols[(int)ImGuiCol.HeaderHovered], styleCols[(int)ImGuiCol.HeaderActive], styleCols[(int)ImGuiCol.Text]);
        }
        else if (active)
            (button, hovered, pressed, text) = (Theme.ColGold, Theme.ColGold, Theme.ColGold, Theme.ColHighlight);
        else
            (button, hovered, pressed, text) = (Vector4.Zero, Theme.ColGoldSub, Theme.ColGoldMid, Theme.ColWhite);

        ImGui.SetCursorPosX(ImGui.GetCursorPosX() + 6f);
        bool clicked;
        using (ImRaii.PushColor(ImGuiCol.Button, button).Push(ImGuiCol.ButtonHovered, hovered)
                     .Push(ImGuiCol.ButtonActive, pressed).Push(ImGuiCol.Text, text))
        using (ImRaii.PushStyle(ImGuiStyleVar.FrameRounding, 5f).Push(ImGuiStyleVar.ButtonTextAlign, new Vector2(0f, 0.5f)))
            clicked = ImGui.Button(label, new Vector2(ImGui.GetContentRegionAvail().X - 6f, 30));
        if (clicked)
        {
            selectedSection = index;
            configuration.LastSelectedSection = (int)index;
            configuration.Save();
            ExitSearchMode();
        }
        return clicked;
    }

    // ── Main content ──────────────────────────────────────────────────────────

    private void DrawMain(float height)
    {
        using var colors  = PanelColors(Theme.ColSecondary);
        using var padding = ImRaii.PushStyle(ImGuiStyleVar.WindowPadding, new Vector2(8, 0));
        ImGui.BeginChild("##main", new Vector2(0, height), false);

        if (searchModeActive)
        {
            DrawSearchResults();
        }
        else
        {
            currentDrawSection = selectedSection;
            switch (selectedSection)
            {
                case ConfigSection.Client:     DrawClientSection();     break;
                case ConfigSection.Login:      DrawLoginSection();      break;
                case ConfigSection.Indicators: DrawIndicatorsSection(); break;
                case ConfigSection.Database:   DrawDatabaseSection();   break;
                case ConfigSection.Characters: DrawCharactersSection(); break;
                case ConfigSection.Bids:       DrawBidsSection();       break;
                case ConfigSection.Addresses:  DrawAddressesSection();  break;
                case ConfigSection.About:      DrawAboutSection();      break;
                case ConfigSection.Social:     DrawSocialSection();     break;
            }
        }

        ImGui.EndChild();
    }
}
