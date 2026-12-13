using System;
using System.Linq;
using System.Numerics;
using System.Text.RegularExpressions;
using Dalamud.Bindings.ImGui;
using Dalamud.Interface.Windowing;
using Dalamud.Plugin.Services;

namespace HoliestFluffiness.Windows;

// Docks an "Add to addresses" button under the estate placard, which opens the add modal pre-filled
// with the plot's district, ward and plot. Above rather than beside, so it never covers the lottery panel.
public sealed class EstateQuickAddWindow : Window
{
    private readonly Configuration config;
    private readonly CharacterDb characterDb;
    private readonly IGameGui gameGui;
    private readonly Action<string, int, int> onAdd;
    private readonly Action<int> onEdit;

    private const string AddonName = "HousingSignBoard";

    // "Plot 29, 4th Ward, Mist (Medium)"
    private static readonly Regex LocationRx = new(@"Plot (\d+), (\d+)\w+ Ward, ([^(\r\n]+)", RegexOptions.Compiled);

    private sealed record EstatePlot(string District, int Ward, int Plot);

    private EstatePlot? plot;
    private AddressRecord? saved;
    private int savedVersion = -1;

    // The placard fills in over a few frames, so reparse a few times a second while it is open
    private nint lastParsedAddon;
    private long nextParseMs;
    private const long ReparseMs = 250;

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
        config.CharactersDbEnabled && config.AddressesEnabled && config.AddressQuickAddEnabled;

    public override unsafe void PreOpenCheck()
    {
        var addon = Enabled ? Common.GetVisibleAddon(gameGui, AddonName) : null;
        var now   = Environment.TickCount64;
        if (addon == null)
        {
            plot = null;
            lastParsedAddon = 0;
        }
        else if ((nint)addon != lastParsedAddon || now >= nextParseMs)
        {
            lastParsedAddon = (nint)addon;
            nextParseMs     = now + ReparseMs;

            var parsed  = Parse(LotterySaleWindow.ReadAllText(addon));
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

    public override unsafe void PreDraw()
    {
        Common.PushWindowTheme();

        var addon = Common.GetVisibleAddon(gameGui, AddonName);
        if (addon == null || addon->WindowNode == null) return;

        var win = &addon->WindowNode->AtkResNode;
        var topLeft = Common.GetNodePosition(win);
        // Pivot at the bottom-left, so the window sits right on top of the placard whatever its height
        ImGui.SetNextWindowPos(topLeft, ImGuiCond.Always, new Vector2(0, 1));
    }

    public override void PostDraw() => Common.PopWindowTheme();

    public override void Draw()
    {
        if (plot == null) return;

        if (saved != null)
        {
            ImGui.AlignTextToFramePadding();
            Common.GoldText($"Already added as \"{saved.Name}\"");
            ImGui.SameLine();
            Common.PushGoldButton();
            if (ImGui.Button("Edit##hfestatequickedit"))
                onEdit(saved.Id);
            Common.PopGoldButton();
            return;
        }

        Common.PushGreenButton();
        if (ImGui.Button("Add to addresses##hfestatequickadd"))
            onAdd(plot.District, plot.Ward, plot.Plot);
        Common.PopGreenButton();
    }

    private static EstatePlot? Parse(string text)
    {
        var m = LocationRx.Match(text);
        if (!m.Success) return null;

        var district = HousingDistricts.Normalize(m.Groups[3].Value.Trim());
        if (!HousingDistricts.TerritoryIds.ContainsKey(district)) return null;

        return new EstatePlot(district, int.Parse(m.Groups[2].Value), int.Parse(m.Groups[1].Value));
    }
}
