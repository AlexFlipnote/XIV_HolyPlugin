using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using Dalamud.Bindings.ImGui;
using Dalamud.Interface;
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
    private readonly Action<string, string> onSwitchCharacter;
    private readonly Action<CharacterRecord, HousingBidRecord> onGoToBid;
    private readonly Action onClientSettingsChanged;
    private readonly FileDialogManager fileDialogManager = new() { AddedWindowFlags = ImGuiWindowFlags.NoCollapse };

    private readonly WotsitHandler wotsitHandler;

    private readonly IFontHandle? titleFont;

    private ConfigSection selectedSection;
    private ConfigSection currentDrawSection;
    private string searchQuery = "";
    private bool searchModeActive;
    private string cachedSearchQuery = "\0"; // sentinel, never a real trimmed query, forces first compute
    private int cachedSearchVersion = -1;
    private int cachedSearchHidden; // bit per hidden section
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
        patHandler = ctx.PatHandler;
        lotteryRun = ctx.LotteryRunHandler;
        characterUpdate = ctx.CharacterUpdateHandler;
        aliasHandler = ctx.AliasHandler;
        aliasEditWindow = ctx.AliasEditWindow;
        wotsitHandler = ctx.WotsitHandler;
        aliasEditWindow.Saved += LoadAliases;
        switchBusyReason = ctx.SwitchBusyReason;
        onSwitchCharacter = ctx.OnSwitchCharacter;
        onGoToBid = ctx.OnGoToBid;
        onClientSettingsChanged = ctx.OnClientSettingsChanged;
        onTestDoorbell = ctx.OnTestDoorbell;
        selectedSection = (ConfigSection)configuration.LastSelectedSection;
        if (IsSectionHidden(selectedSection))
            selectedSection = ToggleSection(selectedSection);

        SizeConstraints = new WindowSizeConstraints
        {
            MinimumSize = new Vector2(540, 300),
            MaximumSize = new Vector2(float.MaxValue, float.MaxValue),
        };

        Size          = new Vector2(720, 540);
        SizeCondition = ImGuiCond.FirstUseEver;
    }

    public void NavigateTo(ConfigSection section)
    {
        if (IsSectionHidden(section))
            section = ToggleSection(section);

        selectedSection = section;
        configuration.LastSelectedSection = (int)section;
        configuration.Save();
        LoadSection(section);
    }

    // Pages that only show in the sidebar once turned on, in sidebar order
    private static readonly ConfigSection[] OptInSections =
        [ConfigSection.Characters, ConfigSection.Bids, ConfigSection.Aliases];

    private bool IsSectionHidden(ConfigSection section) => section switch
    {
        ConfigSection.Characters => !configuration.CharactersDbEnabled,
        ConfigSection.Bids       => !configuration.CharactersDbEnabled || !configuration.BidsEnabled,
        ConfigSection.Aliases    => !configuration.AliasesEnabled,
        _                        => !Enum.IsDefined(section), // a removed page can still be the saved one
    };

    // Where an opt-in page is turned on, so asking for a hidden one lands on its toggle
    private ConfigSection ToggleSection(ConfigSection section) => section switch
    {
        ConfigSection.Aliases => ConfigSection.Client,
        ConfigSection.Bids when configuration.CharactersDbEnabled => ConfigSection.Housing,
        _                     => ConfigSection.Database,
    };

    private void LoadSection(ConfigSection section)
    {
        switch (section)
        {
            case ConfigSection.Characters: LoadCharacters(); break;
            case ConfigSection.Bids:       LoadBids();       break;
            case ConfigSection.Aliases:    LoadAliases();    break;
        }
    }

    // A null key just opens the section, which is what whole-section search results do
    private void JumpTo(ConfigSection section, string? key)
    {
        NavigateTo(section);
        featureFilter = FeatureFilter.All;
        if (key != null && featureOfSetting.TryGetValue((section, key), out var feature)) openFeatures.Add(feature);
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
        SizeConstraints = OptInSections.Contains(selectedSection) // the table pages
            ? new WindowSizeConstraints { MinimumSize = new Vector2(700, 380), MaximumSize = new Vector2(float.MaxValue, float.MaxValue) }
            : new WindowSizeConstraints { MinimumSize = new Vector2(540, 300), MaximumSize = new Vector2(float.MaxValue, float.MaxValue) };
    }

    private protected override UiScope PushFrameStyle() => GlobalStyle().PushStyle(ImGuiStyleVar.WindowPadding, Vector2.Zero);

    // Drawn after the config window's style stack is popped, or the dialog inherits its transparent WindowBg
    protected override void AfterEnd()
    {
        fileDialogManager.Draw();
    }

    protected override void DrawContent()
    {
        if (!searchIndexWarmed || countsStale)
        {
            var start = ImGui.GetCursorPos();
            WarmSearchIndex();
            ImGui.SetCursorPos(start); // the hidden pass takes up the whole window, or the first frame is empty
            searchIndexWarmed = true;
            countsStale       = false;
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

    // Things can be turned on from elsewhere, like the FPS limit in the server bar, so recount on every open
    private bool countsStale = true;

    // The same without the config window being open. True when it had to be done.
    public bool WarmSearchIndexHidden()
    {
        if (searchIndexWarmed) return false;
        searchIndexWarmed = true; // first, so a page that throws can't do it again every frame

        ImGui.SetNextWindowPos(ImGui.GetMainViewport().Pos);
        ImGui.SetNextWindowSize(new Vector2(600, 420));
        using (ImRaii.PushStyle(ImGuiStyleVar.Alpha, 0f))
        {
            ImGui.Begin("##HFSearchWarmup", ImGuiWindowFlags.NoDecoration | ImGuiWindowFlags.NoInputs | ImGuiWindowFlags.NoBackground |
                ImGuiWindowFlags.NoSavedSettings | ImGuiWindowFlags.NoFocusOnAppearing | ImGuiWindowFlags.NoBringToFrontOnFocus);
            try { WarmSearchIndex(); }
            finally { ImGui.End(); }
        }
        return true;
    }

    private void WarmSearchIndex()
    {
        var savedSection = currentDrawSection;
        indexing = true;

        ImGui.SetCursorPos(Vector2.Zero);
        using (ImRaii.PushStyle(ImGuiStyleVar.Alpha, 0f))
        {
            // Needs a real size: a zero-area child gets SkipItems'd and nothing inside registers
            ImGui.BeginChild("##searchwarmup", ImGui.GetContentRegionAvail(), false,
                ImGuiWindowFlags.NoInputs | ImGuiWindowFlags.NoScrollbar | ImGuiWindowFlags.NoScrollWithMouse | ImGuiWindowFlags.NoNav);

            foreach (var section in new[]
                     {
                         ConfigSection.Client, ConfigSection.Performance, ConfigSection.Indicators, ConfigSection.Combat, ConfigSection.Login,
                         ConfigSection.Social, ConfigSection.Housing, ConfigSection.Database,
                     })
            {
                currentDrawSection = section;
                switch (section)
                {
                    case ConfigSection.Client:     DrawClientSection();     break;
                    case ConfigSection.Performance: DrawPerformanceSection(); break;
                    case ConfigSection.Combat:     DrawCombatSection();     break;
                    case ConfigSection.Login:      DrawLoginSection();      break;
                    case ConfigSection.Indicators: DrawIndicatorsSection(); break;
                    case ConfigSection.Social:     DrawSocialSection();     break;
                    case ConfigSection.Housing:    DrawHousingSection();    break;
                    case ConfigSection.Database:   DrawDatabaseSection();   break;
                }
            }

            ImGui.EndChild();
        }

        indexing = false;
        currentDrawSection = savedSection;
    }

    private void CancelTasks()
    {
        testAllCts?.Cancel();
        accessoryCts?.Cancel();
    }

    // Plugin unload only; tasks already hold their tokens, so disposing the sources is safe
    public void Dispose()
    {
        Async.CancelAndDispose(ref testAllCts);
        Async.CancelAndDispose(ref accessoryCts);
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
        countsStale = true;
        LoadSection(selectedSection);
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

            using (ImRaii.PushStyle(ImGuiStyleVar.ItemSpacing, new Vector2(8, 2)))
            {
                ImGui.Dummy(new Vector2(0, 2));

                SidebarItem(ConfigSection.Client);
                SidebarItem(ConfigSection.Performance);
                SidebarItem(ConfigSection.Indicators);
                SidebarItem(ConfigSection.Combat);
                SidebarItem(ConfigSection.Login);
                SidebarItem(ConfigSection.Social);
                SidebarItem(ConfigSection.Housing);
                SidebarItem(ConfigSection.Database);

                // Opt-in pages get their own group between the lines, gone when nothing is turned on
                if (OptInSections.Any(section => !IsSectionHidden(section)))
                {
                    ImGui.Dummy(new Vector2(0, 4));
                    SidebarSeparator();
                    foreach (var section in OptInSections)
                        if (!IsSectionHidden(section) && SidebarItem(section))
                            LoadSection(section);
                }

                ImGui.Dummy(new Vector2(0, 4));
                SidebarSeparator();
                SidebarItem(ConfigSection.About);
            }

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
        Widgets.SearchField($"##settingssearch{searchBoxGeneration}", "Search settings...", ref searchQuery, ImGui.GetContentRegionAvail().X - 6f);
        Ui.TooltipOnHover("Searches section names, group headers, and individual settings.");
        // Only latches search mode on; ExitSearchMode is the only thing that turns it off
        if (ImGui.IsItemActive() || ImGui.IsItemFocused())
            searchModeActive = true;
    }

    private static FontAwesomeIcon SectionIcon(ConfigSection section) => section switch
    {
        ConfigSection.Client      => FontAwesomeIcon.Desktop,
        ConfigSection.Performance => FontAwesomeIcon.TachometerAlt,
        ConfigSection.Indicators  => FontAwesomeIcon.WindowMaximize,
        ConfigSection.Combat      => FontAwesomeIcon.Crosshairs,
        ConfigSection.Login       => FontAwesomeIcon.SignInAlt,
        ConfigSection.Social      => FontAwesomeIcon.Users,
        ConfigSection.Housing     => FontAwesomeIcon.Home,
        ConfigSection.Database    => FontAwesomeIcon.Database,
        ConfigSection.Characters  => FontAwesomeIcon.AddressCard,
        ConfigSection.Bids        => FontAwesomeIcon.Gavel,
        ConfigSection.About       => FontAwesomeIcon.InfoCircle,
        _                         => FontAwesomeIcon.Terminal,
    };

    private bool SidebarItem(ConfigSection index)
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
            (button, hovered, pressed, text) = (Theme.ColGoldSub, Theme.ColGoldSub, Theme.ColGoldMid, Theme.ColGold);
        else
            (button, hovered, pressed, text) = (Vector4.Zero, Theme.ColGoldSub, Theme.ColGoldMid, Theme.ColWhite);

        ImGui.SetCursorPosX(ImGui.GetCursorPosX() + 6f);
        bool clicked;
        using (ImRaii.PushColor(ImGuiCol.Button, button).Push(ImGuiCol.ButtonHovered, hovered)
                     .Push(ImGuiCol.ButtonActive, pressed))
        using (ImRaii.PushStyle(ImGuiStyleVar.FrameRounding, 5f))
            clicked = ImGui.Button($"##nav{index}", new Vector2(ImGui.GetContentRegionAvail().X - 6f, 30));

        var min   = ImGui.GetItemRectMin();
        var max   = ImGui.GetItemRectMax();
        var dl    = ImGui.GetWindowDrawList();
        var textY = min.Y + (max.Y - min.Y - ImGui.GetTextLineHeight()) / 2f;
        Widgets.Icon(dl, SectionIcon(index), new Vector2(min.X + 17f, (min.Y + max.Y) / 2f), text, 0.9f);
        dl.AddText(new Vector2(min.X + 34f, textY), ImGui.GetColorU32(text), SearchIndex.DisplayName(index));
        if (featuresOn.TryGetValue(index, out var on))
        {
            var count = on.ToString();
            dl.AddText(new Vector2(max.X - 9f - ImGui.CalcTextSize(count).X, textY), ImGui.GetColorU32(Theme.ColWhiteDim), count);
        }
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
                case ConfigSection.Performance: DrawPerformanceSection(); break;
                case ConfigSection.Combat:     DrawCombatSection();     break;
                case ConfigSection.Login:      DrawLoginSection();      break;
                case ConfigSection.Indicators: DrawIndicatorsSection(); break;
                case ConfigSection.Database:   DrawDatabaseSection();   break;
                case ConfigSection.Characters: DrawCharactersSection(); break;
                case ConfigSection.Bids:       DrawBidsSection();       break;
                case ConfigSection.Aliases:    DrawAliasesSection();    break;
                case ConfigSection.About:      DrawAboutSection();      break;
                case ConfigSection.Social:     DrawSocialSection();     break;
                case ConfigSection.Housing:    DrawHousingSection();    break;
            }
        }

        ImGui.EndChild();
    }
}
