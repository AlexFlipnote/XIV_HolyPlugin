using System;
using System.Linq;
using System.Numerics;
using Dalamud.Bindings.ImGui;
using Dalamud.Interface;
using Dalamud.Plugin.Services;

namespace HoliestFluffiness.Windows;

// Docks an "Add to addresses" button under the estate placard, which opens the add modal pre-filled
// with the plot's district, ward and plot. Above rather than beside, so it never covers the lottery panel.
public sealed class EstateQuickAddWindow : HfWindow
{
    private readonly Configuration config;
    private readonly CharacterDb characterDb;
    private readonly IGameGui gameGui;
    private readonly Action<string, int, int> onAdd;
    private readonly Action<int> onEdit;

    private sealed record EstatePlot(string District, int Ward, int Plot);

    private EstatePlot? plot;
    private AddressRecord? saved;
    private int savedVersion = -1;

    // The placard fills in over a few frames, so reparse a few times a second while it is open
    private readonly AddonPoller poller = new(250);

    public EstateQuickAddWindow(Configuration config, CharacterDb characterDb, IGameGui gameGui, Action<string, int, int> onAdd, Action<int> onEdit)
        : base("##HFEstateQuickAdd",
            ImGuiWindowFlags.NoTitleBar | ImGuiWindowFlags.NoResize | ImGuiWindowFlags.NoMove |
            ImGuiWindowFlags.AlwaysAutoResize | ImGuiWindowFlags.NoSavedSettings |
            ImGuiWindowFlags.NoFocusOnAppearing | ImGuiWindowFlags.NoNav | ImGuiWindowFlags.NoScrollbar)
    {
        this.config      = config;
        this.characterDb = characterDb;
        this.gameGui     = gameGui;
        this.onAdd       = onAdd;
        this.onEdit      = onEdit;

        ShowCloseButton    = false;
        AllowPinning       = false;
        AllowClickthrough  = false;
        RespectCloseHotkey = false;
    }

    private bool Enabled =>
        config.AddressesEnabled && config.AddressQuickAddEnabled;

    internal bool IsPreview { get; private set; }

    internal void Preview(bool isSaved)
    {
        IsPreview = true;
        plot      = new EstatePlot("Mist", 17, 45);
        saved     = isSaved ? new AddressRecord { Name = "Fluffy's house" } : null;
    }

    internal void EndPreview()
    {
        IsPreview = false;
        plot      = null;
        saved     = null;
    }

    private protected override UiScope PushFrameStyle() => Styles.WindowTheme();

    protected override unsafe void BeforeBegin()
    {
        var addon = Addons.GetVisibleAddon(AddonNames.HousingSignBoard);
        if (addon == null || addon->WindowNode == null)
        {
            if (IsPreview) ImGui.SetNextWindowPos(ImGui.GetMainViewport().GetCenter(), ImGuiCond.Always, new Vector2(0.5f, 0.5f));
            return;
        }

        var win = &addon->WindowNode->AtkResNode;
        var topLeft = Addons.GetNodePosition(win);
        // Pivot at the bottom-left, so the window sits right on top of the placard whatever its height
        ImGui.SetNextWindowPos(topLeft, ImGuiCond.Always, new Vector2(0, 1));
    }

    public override unsafe void PreOpenCheck()
    {
        var addon = Enabled ? Addons.GetVisibleAddon(AddonNames.HousingSignBoard) : null;
        if (IsPreview)
        {
            if (addon == null)
            {
                IsOpen = true;
                return;
            }
            EndPreview();
        }

        if (addon == null)
        {
            plot = null;
            poller.ShouldRead(null);
        }
        else if (poller.ShouldRead(addon))
        {
            var parsed  = Parse(HousingSignBoard.ReadAllText(addon));
            var version = characterDb.AddressesVersion;
            if (parsed != plot || version != savedVersion)
            {
                plot         = parsed;
                savedVersion = version;
                saved = parsed == null ? null : characterDb.GetAllAddresses()
                    .FirstOrDefault(a => HousingDistricts.Normalize(a.District) == parsed.District &&
                                         a.Ward == parsed.Ward && a.Plot == parsed.Plot);
            }
        }

        IsOpen = plot != null;
    }

    protected override void DrawContent()
    {
        if (plot == null) return;

        if (saved != null)
        {
            ImGui.AlignTextToFramePadding();
            Ui.GoldText($"Already added as \"{saved.Name}\"");
            ImGui.SameLine();
            using (Styles.GoldButton())
            {
                if (Widgets.Button(FontAwesomeIcon.Pen, "Edit##hfestatequickedit"))
                    onEdit(saved.Id);
            }
            return;
        }

        using (Styles.PrimaryButton())
        {
            if (Widgets.Button(FontAwesomeIcon.Plus, "Add to addresses##hfestatequickadd"))
                onAdd(plot.District, plot.Ward, plot.Plot);
        }
    }

    private static EstatePlot? Parse(string text)
    {
        if (HousingSignBoard.ParseLocation(text) is not { } loc) return null;
        if (!HousingDistricts.TerritoryIds.ContainsKey(loc.District)) return null;
        return new EstatePlot(loc.District, loc.Ward, loc.Plot);
    }
}
