using System;
using System.Globalization;
using System.Numerics;
using System.Text;
using System.Text.RegularExpressions;
using Dalamud.Bindings.ImGui;
using Dalamud.Interface;
using Dalamud.Interface.Utility;
using Dalamud.Plugin.Services;
using FFXIVClientStructs.FFXIV.Component.GUI;

namespace HoliestFluffiness.Windows;

// Docks to the right of the native "For Sale" placard for lottery plots: entries, odds and a "Copy sale" button.
// Read passively from the placard's text; nothing is requested from the server.
public sealed class LotterySaleWindow : HfWindow
{
    private readonly Configuration config;
    private readonly CharacterDb characterDb;
    private readonly IObjectTable objectTable;

    private const float WindowWidth = 260f;

    private static readonly Regex ParticipantsRx = new(@"Current participants:\s*([\d,]+)", RegexOptions.Compiled | RegexOptions.IgnoreCase);
    private static readonly Regex DeadlineRx     = new(@"Accepting entries until (.+?)\.?\r?$", RegexOptions.Compiled | RegexOptions.Multiline);
    private static readonly Regex PriceRx        = new(@"([\d,]{5,})\s*Gil", RegexOptions.Compiled | RegexOptions.IgnoreCase);
    private static readonly Regex SizeRx         = new(@"^(Small|Medium|Large)\r?$", RegexOptions.Compiled | RegexOptions.Multiline);

    private sealed record SaleInfo(
        string District, int Ward, int Plot, int Entries,
        string? Deadline, string? Price, string? Size, bool FcAllowed, bool PrivateAllowed);

    private SaleInfo? sale;
    private string? world;

    // Own tracked bid on this plot, since an entered player is already in the participant count.
    // Requeried on plot change, otherwise at most once a second.
    private HousingBidRecord? ownBid;
    private string ownBidKey = string.Empty;
    private DateTime ownBidCheckedAt = DateTime.MinValue;

    // Plot the auto-copy last fired for while the placard stayed open; cleared when it closes so
    // opening the same placard again copies again (entry counts may have moved since).
    private string? autoCopiedKey;

    // The placard fills its fields in over a few frames, so the auto-copy waits for price and size
    // to show up (or this long since the plot first parsed) before copying a partial line.
    private string? autoCopyPendingKey;
    private DateTime autoCopyPendingSince;
    private static readonly TimeSpan AutoCopyMaxWait = TimeSpan.FromSeconds(2);

    // True while a /hw bid run is driving the placard; auto-copy stays off for it
    private readonly Func<bool> placardBidRunning;

    public LotterySaleWindow(Configuration config, CharacterDb characterDb, IObjectTable objectTable, Func<bool> placardBidRunning)
        : base("Lottery##HFLotterySale", ImGuiWindowFlags.NoCollapse | ImGuiWindowFlags.NoResize | ImGuiWindowFlags.NoSavedSettings)
    {
        this.config            = config;
        this.characterDb       = characterDb;
        this.objectTable       = objectTable;
        this.placardBidRunning = placardBidRunning;

        ShowCloseButton    = false;
        AllowPinning       = false;
        AllowClickthrough  = false;
        RespectCloseHotkey = false;
    }

    // Parsing is expensive. A new placard parses at once; an open one rechecks 4x a second since price and size arrive late.
    private readonly AddonPoller poller = new(250);

    private protected override UiScope PushFrameStyle() => Styles.WindowTheme();

    internal bool IsPreview { get; private set; }

    internal void Preview(bool entered)
    {
        IsPreview = true;
        world     = "Phantom";
        sale      = new SaleInfo("Mist", 17, 45, 44, "1/9/2027 3:59 p.m.", "16,000,000", "Medium", true, false);
        ownBid    = entered ? new HousingBidRecord { BidNumber = 12, BidType = BidType.FC } : null;
        ownBidKey = string.Empty; // or the real one never gets looked up again
    }

    internal void EndPreview()
    {
        IsPreview = false;
        sale      = null;
        ownBid    = null;
    }

    protected override unsafe void BeforeBegin()
    {
        if (Addons.DockNextWindowRightOf(GetAddon(), WindowWidth) || !IsPreview) return;
        ImGui.SetNextWindowPos(ImGui.GetMainViewport().GetCenter(), ImGuiCond.Appearing, new Vector2(0.5f, 0.5f));
        ImGui.SetNextWindowSize(new Vector2(WindowWidth, 320f), ImGuiCond.Always);
    }

    public override unsafe void PreOpenCheck()
    {
        var addon = config.WardInfoWindowEnabled ? GetAddon() : null;
        if (IsPreview)
        {
            // A real placard wins. Returning early also keeps the auto-copy away from the clipboard
            if (addon == null)
            {
                IsOpen = true;
                return;
            }
            EndPreview();
        }

        if (addon == null)
        {
            sale = null;
            poller.ShouldRead(null);
        }
        else if (poller.ShouldRead(addon))
        {
            sale = Parse(HousingSignBoard.ReadAllText(addon));

            if (sale != null && Player.TryGetLocal(objectTable, out var player))
            {
                world = player.CurrentWorld.ValueNullable?.Name.ExtractText();
                RefreshOwnBid(Player.CharacterKey(player), sale);
            }
        }

        IsOpen = sale != null;
        TryAutoCopy();
    }

    private void TryAutoCopy()
    {
        if (sale == null)
        {
            autoCopiedKey      = null;
            autoCopyPendingKey = null;
            return;
        }

        if (!config.LotteryAutoCopy) return;

        var key = $"{world}|{sale.District}|{sale.Ward}|{sale.Plot}";
        if (key == autoCopiedKey) return;

        // Count the placard a /hw bid run opened as already copied, so it doesn't copy once the run
        // finishes and leaves it open; opening it again later copies as usual
        if (placardBidRunning())
        {
            autoCopiedKey      = key;
            autoCopyPendingKey = null;
            return;
        }

        if (key != autoCopyPendingKey)
        {
            autoCopyPendingKey   = key;
            autoCopyPendingSince = DateTime.UtcNow;
        }

        var complete = sale.Price != null && sale.Size != null;
        if (!complete && DateTime.UtcNow - autoCopyPendingSince < AutoCopyMaxWait) return;

        autoCopiedKey = key;
        ImGui.SetClipboardText(CopyText(sale));
        Toasts.Show("Lottery", "Sale auto-copied to clipboard.");
    }

    protected override void DrawContent()
    {
        if (sale == null) return;

        Ui.Title($"{sale.District} W{sale.Ward} P{sale.Plot}");
        if (!string.IsNullOrEmpty(world)) Ui.DimmedText(world);
        ImGui.Dummy(new Vector2(0, 2));

        // An entered player is already part of the participant count; otherwise entering adds one.
        var pool   = ownBid != null ? Math.Max(sale.Entries, 1) : sale.Entries + 1;
        var chance = 100.0 / pool;
        var tileW  = (ImGui.GetContentRegionAvail().X - ImGui.GetStyle().ItemSpacing.X) / 2f;
        Widgets.Tile(sale.Entries.ToString(), sale.Entries == 1 ? "entry" : "entries", tileW);
        ImGui.SameLine();
        Widgets.Tile(FormatChance(chance), ownBid != null ? "chance to win" : "if you enter", tileW);
        Ui.TooltipOnHover($"1 in {pool}");

        if (ownBid != null)
            Ui.GreenText($"Entered (#{ownBid.BidNumber}, {(ownBid.BidType == BidType.FC ? "FC" : "Private")})");

        ImGui.Dummy(new Vector2(0, 2));

        if (sale.Size  != null) Row("Size",  sale.Size);
        if (sale.Price != null) Row("Price", $"{sale.Price} gil");
        Row("Buyers", (sale.FcAllowed, sale.PrivateAllowed) switch
        {
            (true, true)  => "FC + Private",
            (true, false) => "FC only",
            (false, true) => "Private only",
            _             => "?",
        });
        if (sale.Deadline != null) Row("Ends", sale.Deadline);

        // Pinned to the bottom of the docked panel so it lines up near the native buttons.
        var buttonHeight = ImGui.GetFrameHeight();
        var bottomY = ImGui.GetWindowHeight() - buttonHeight - ImGui.GetStyle().WindowPadding.Y;
        if (ImGui.GetCursorPosY() < bottomY) ImGui.SetCursorPosY(bottomY);

        using (Styles.PrimaryButton())
        {
            if (Widgets.Button(FontAwesomeIcon.Copy, "Copy sale##hflotterycopy", -1f))
            {
                ImGui.SetClipboardText(CopyText(sale));
                Toasts.Show("Lottery", "Sale copied to clipboard.");
            }
        }
    }

    // "[Phantom] Mist W17 P45 M -> 44 (16,000,000)". Readable without the plugin or site, and the
    // holy.ffxiv.watch sketch book parses it; any part the placard didn't show is left out.
    private string CopyText(SaleInfo s)
    {
        var sb = new StringBuilder();
        if (!string.IsNullOrEmpty(world)) sb.Append($"[{world}] ");
        sb.Append($"{ShortDistrict(s.District)} W{s.Ward} P{s.Plot}");
        if (s.Size != null) sb.Append($" {s.Size[0]}");
        sb.Append($" -> {s.Entries}");
        if (s.Price != null) sb.Append($" ({s.Price})");
        return sb.ToString();
    }

    private static void Row(string label, string value)
    {
        Ui.DimmedText(label);
        ImGui.SameLine(60f * ImGuiHelpers.GlobalScale);
        ImGui.TextUnformatted(value);
    }

    private static string FormatChance(double pct) =>
        pct.ToString(pct >= 10 ? "0.#" : "0.##", CultureInfo.InvariantCulture) + "%";

    private static string ShortDistrict(string district) => district switch
    {
        "The Lavender Beds" => "Lavender",
        "The Goblet"        => "Goblet",
        _                   => district,
    };

    private void RefreshOwnBid(string charKey, SaleInfo s)
    {
        var key = $"{charKey}|{s.District}|{s.Ward}|{s.Plot}";
        if (key == ownBidKey && DateTime.UtcNow - ownBidCheckedAt < TimeSpan.FromSeconds(1)) return;

        ownBidKey       = key;
        ownBidCheckedAt = DateTime.UtcNow;
        ownBid = characterDb.GetBidsByCharacter(charKey)
            .Find(b => HousingDistricts.Normalize(b.District) == s.District && b.Ward == s.Ward && b.Plot == s.Plot);
    }

    private static SaleInfo? Parse(string text)
    {
        if (!text.Contains("Selling via lottery", StringComparison.OrdinalIgnoreCase)) return null;

        var loc = HousingSignBoard.ParseLocation(text);
        var participants = ParticipantsRx.Match(text);
        if (loc is not { } location || !participants.Success) return null;
        if (!int.TryParse(participants.Groups[1].Value.Replace(",", ""), out var entries)) return null;

        var deadline = DeadlineRx.Match(text);
        var price    = PriceRx.Match(text);
        var size     = SizeRx.Match(text);

        return new SaleInfo(
            location.District,
            location.Ward,
            location.Plot,
            entries,
            deadline.Success ? deadline.Groups[1].Value.Trim() : null,
            price.Success ? price.Groups[1].Value : null,
            size.Success ? size.Groups[1].Value : null,
            text.Contains("Available to free companies", StringComparison.OrdinalIgnoreCase),
            text.Contains("Available to private buyers", StringComparison.OrdinalIgnoreCase));
    }

    private unsafe AtkUnitBase* GetAddon()
    {
        return Addons.GetVisibleAddon(AddonNames.HousingSignBoard);
    }
}
