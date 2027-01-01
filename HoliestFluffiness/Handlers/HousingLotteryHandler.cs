using System;
using System.Text.RegularExpressions;
using Dalamud.Game.Addon.Events;
using Dalamud.Game.Addon.Events.EventDataTypes;
using Dalamud.Game.Addon.Lifecycle;
using Dalamud.Game.Addon.Lifecycle.AddonArgTypes;
using Dalamud.Game.Chat;
using Dalamud.Plugin.Services;
using FFXIVClientStructs.FFXIV.Client.UI;
using FFXIVClientStructs.FFXIV.Component.GUI;

namespace HoliestFluffiness.Handlers;

public sealed class HousingLotteryHandler : IDisposable
{
    private readonly Configuration config;
    private readonly CharacterDb characterDb;
    private readonly IAddonLifecycle addonLifecycle;
    private readonly IAddonEventManager addonEventManager;
    private readonly IObjectTable objectTable;
    private readonly IChatGui chatGui;
    private readonly IPluginLog log;

    private IAddonEventHandle? resultYesHandle;


    // AtkValues indices for the housing lottery entry block
    private const int IdxStatus   = 119;
    private const int IdxLocation = 121;
    private const int IdxBidNum   = 122;
    private const int IdxBidType  = 123;

    // Deduplication: only process when the key fields change
    private string lastLocation = string.Empty;
    private string lastBidNum   = string.Empty;
    private string lastStatus   = string.Empty;

    // Captured from SelectYesNoTextScroll (bid confirmation dialog) before chat message fires
    private BidType pendingBidType = BidType.Private;

    private static readonly Regex LocationRx = new(@"Plot (\d+), (\d+)\w+ Ward, ([^(\r\n]+)", RegexOptions.Compiled);
    private static readonly Regex BidNumRx   = new(@"Lottery Number:\s*(\d+)", RegexOptions.Compiled);
    // "submitted a lottery entry for plot 4, ward 7, Shirogane. Your lottery number is 3."
    private static readonly Regex SubmitRx   = new(@"lottery entry for plot (\d+), ward (\d+), ([^.]+)\. Your lottery number is (\d+)", RegexOptions.Compiled | RegexOptions.IgnoreCase);

    public HousingLotteryHandler(
        Configuration config, CharacterDb characterDb, IAddonLifecycle addonLifecycle, IAddonEventManager addonEventManager,
        IObjectTable objectTable, IChatGui chatGui, IPluginLog log)
    {
        this.config            = config;
        this.characterDb       = characterDb;
        this.addonLifecycle    = addonLifecycle;
        this.addonEventManager = addonEventManager;
        this.objectTable       = objectTable;
        this.chatGui           = chatGui;
        this.log               = log;

        addonLifecycle.RegisterListener(AddonEvent.PostSetup,    AddonNames.ContentsInfoDetail, OnAddon);
        addonLifecycle.RegisterListener(AddonEvent.PostRefresh,  AddonNames.ContentsInfoDetail, OnAddon);
        addonLifecycle.RegisterListener(AddonEvent.PreFinalize,  AddonNames.ContentsInfoDetail, OnAddonFinalize);
        addonLifecycle.RegisterListener(AddonEvent.PostSetup,    AddonNames.SelectYesNoTextScroll, OnBidConfirmSetup);
        addonLifecycle.RegisterListener(AddonEvent.PostSetup,    AddonNames.SelectYesno, OnResultYesnoSetup);
        addonLifecycle.RegisterListener(AddonEvent.PreFinalize,  AddonNames.SelectYesno, OnResultYesnoFinalize);
        chatGui.ChatMessage += OnChatMessage;
    }

    private unsafe void OnResultYesnoSetup(AddonEvent type, AddonArgs args)
    {
        if (args.Addon.IsNull) return;
        var addon = (AddonSelectYesno*)(void*)args.Addon.Address;
        if (addon == null || addon->AtkValuesCount < 1) return;
        var text = Addons.ReadAtkString(&addon->AtkValues[0]);

        bool isResult = text.Contains("winner of this lottery",   StringComparison.OrdinalIgnoreCase)
                     || text.Contains("full refund of your deposit", StringComparison.OrdinalIgnoreCase)
                     || text.Contains("better luck in the future",   StringComparison.OrdinalIgnoreCase);
        if (!isResult) return;

        if (addon->YesButton == null || addon->YesButton->OwnerNode == null) return;
        if (resultYesHandle != null) { addonEventManager.RemoveEvent(resultYesHandle); resultYesHandle = null; }
        resultYesHandle = addonEventManager.AddEvent(
            (nint)addon, (nint)addon->YesButton->OwnerNode,
            AddonEventType.ButtonClick, OnResultYesClicked);
        log.Debug("HousingLottery: Result dialog detected, hooked Yes button.");
    }

    private void OnAddonFinalize(AddonEvent type, AddonArgs args)
    {
        lastLocation = string.Empty;
        lastBidNum   = string.Empty;
        lastStatus   = string.Empty;
    }

    private void OnResultYesnoFinalize(AddonEvent type, AddonArgs args)
    {
        if (resultYesHandle == null) return;
        addonEventManager.RemoveEvent(resultYesHandle);
        resultYesHandle = null;
    }

    private void OnResultYesClicked(AddonEventType type, AddonEventData data)
    {
        if (!TryGetCharKey(out var charKey)) return;

        var bids = characterDb.GetBidsByCharacter(charKey);
        foreach (var bid in bids)
            characterDb.DeleteBid(bid.Id);

        if (bids.Count > 0)
        {
            Notify("Lottery bid removed.");
            log.Debug("HousingLottery: Removed bid(s) for {Key} via result dialog Yes.", charKey);
        }
    }

    private unsafe void OnBidConfirmSetup(AddonEvent type, AddonArgs args)
    {
        if (args.Addon.IsNull) return;
        var addon = (AtkUnitBase*)(void*)args.Addon.Address;
        if (addon == null || addon->AtkValuesCount < 1) return;
        var text = Addons.ReadAtkString(&addon->AtkValues[0]);
        pendingBidType = text.Contains("free company", StringComparison.OrdinalIgnoreCase)
            ? BidType.FC : BidType.Private;
        log.Debug("HousingLottery: Bid confirmation: type={T}", pendingBidType);
    }

    private void OnAddon(AddonEvent type, AddonArgs args)
    {
        if (args.Addon.IsNull) return;
        unsafe
        {
            var addon = (AtkUnitBase*)(void*)args.Addon.Address;
            if (addon == null || addon->AtkValuesCount <= IdxBidType) return;

            var status   = Addons.ReadAtkString(&addon->AtkValues[IdxStatus]);
            var location = Addons.ReadAtkString(&addon->AtkValues[IdxLocation]);
            var bidNum   = Addons.ReadAtkString(&addon->AtkValues[IdxBidNum]);
            var bidType  = Addons.ReadAtkString(&addon->AtkValues[IdxBidType]);

            if (string.IsNullOrEmpty(location) || string.IsNullOrEmpty(bidNum)) return;

            if (location == lastLocation && bidNum == lastBidNum && status == lastStatus) return;
            lastLocation = location;
            lastBidNum   = bidNum;
            lastStatus   = status;

            log.Debug("HousingLottery: status={S} location={L} bidNum={N} type={T}", status, location, bidNum, bidType);
            ProcessEntry(status, location, bidNum, bidType);
        }
    }

    private void ProcessEntry(string status, string location, string bidNumStr, string bidTypeStr)
    {
        if (!TryGetCharKey(out var charKey)) return;

        var locMatch    = LocationRx.Match(location);
        var bidNumMatch = BidNumRx.Match(bidNumStr);
        if (!locMatch.Success || !bidNumMatch.Success) return;

        int plot     = int.Parse(locMatch.Groups[1].Value);
        int ward     = int.Parse(locMatch.Groups[2].Value);
        var district = HousingDistricts.Normalize(locMatch.Groups[3].Value.Trim());
        int bidNum   = int.Parse(bidNumMatch.Groups[1].Value);

        // Active statuses mean the bid still exists
        bool isActive = status.Contains("Current Entry",             StringComparison.OrdinalIgnoreCase)
                     || status.Contains("Results period in progress", StringComparison.OrdinalIgnoreCase)
                     || status.Contains("Entry period in progress",   StringComparison.OrdinalIgnoreCase);
        bool isOver = !isActive;

        if (isOver)
        {
            var match = characterDb.GetBidsByCharacter(charKey)
                .Find(b => IsSameBid(b, district, ward, plot, bidNum));
            if (match != null)
            {
                characterDb.DeleteBid(match.Id);
                Notify($"Lottery bid removed ({district} W{ward} P{plot}).");
                log.Debug("HousingLottery: Removed concluded bid for {Key}", charKey);
            }
            return;
        }

        var bType = bidTypeStr.Contains("Free Company", StringComparison.OrdinalIgnoreCase)
            ? BidType.FC : BidType.Private;
        if (TrackBid(charKey, district, ward, plot, bidNum, bType))
            log.Debug("HousingLottery: Added bid for {Key}: {D} W{W} P{P} #{N}", charKey, district, ward, plot, bidNum);
    }

    // The bids toggle is hidden while the database is off, so without both there'd be no way to stop it
    private bool TrackingEnabled => config.CharactersDbEnabled && config.BidsEnabled;

    // Stores the bid unless this character already has it; true when it was new.
    // Only adding is off with the toggle: finished bids still get removed, so the list isn't outdated when it's back on.
    private bool TrackBid(string charKey, string district, int ward, int plot, int bidNum, BidType type)
    {
        if (!TrackingEnabled) return false;
        if (characterDb.GetBidsByCharacter(charKey).Exists(b => IsSameBid(b, district, ward, plot, bidNum)))
            return false;

        characterDb.AddBid(new HousingBidRecord
        {
            CharacterKey = charKey,
            District     = district,
            Ward         = ward,
            Plot         = plot,
            BidNumber    = bidNum,
            BidType      = type,
            BidDate      = DateTime.UtcNow,
        });
        Notify($"Lottery bid tracked: {district} W{ward} P{plot} #{bidNum}.");
        return true;
    }

    // The local character's key, or false while the home world can't be resolved yet: bids are
    // never stored under a half key like "Name@"
    private bool TryGetCharKey(out string charKey)
    {
        charKey = "";
        if (objectTable.LocalPlayer is not { } player || string.IsNullOrEmpty(Player.WorldName(player))) return false;
        charKey = Player.CharacterKey(player);
        return true;
    }

    private static bool IsSameBid(HousingBidRecord b, string district, int ward, int plot, int bidNum) =>
        HousingDistricts.Normalize(b.District) == district && b.Ward == ward && b.Plot == plot && b.BidNumber == bidNum;

    private void OnChatMessage(IHandleableChatMessage message)
    {
        var text = message.Message.ToString();
        if (!text.Contains("lottery", StringComparison.OrdinalIgnoreCase)) return;
        // Our own lines ("[HF] Lottery results stopped: ... refund(s) taken") would read as a conclusion
        // and wipe the logged in character's bids
        if (text.Contains("[HF]", StringComparison.Ordinal)) return;

        if (!TryGetCharKey(out var charKey)) return;

        // Captured immediately when the player places the bid
        var sub = SubmitRx.Match(text);
        if (sub.Success)
        {
            int plot     = int.Parse(sub.Groups[1].Value);
            int ward     = int.Parse(sub.Groups[2].Value);
            var district = HousingDistricts.Normalize(sub.Groups[3].Value.Trim());
            int bidNum   = int.Parse(sub.Groups[4].Value);

            // Only this line means a bid was just placed; the Timers window also reports older bids
            if (TrackingEnabled && config.LotteryBidSound)
                SoundEngine.PlayConfigured(config.LotteryBidSoundPath, SoundPaths.LotteryBid, config.LotteryBidSoundVolume);

            if (TrackBid(charKey, district, ward, plot, bidNum, pendingBidType))
                log.Debug("HousingLottery: Captured from submission message: {D} W{W} P{P} #{N}", district, ward, plot, bidNum);
            return;
        }

        if (!text.Contains("refund",  StringComparison.OrdinalIgnoreCase) &&
            !text.Contains("awarded", StringComparison.OrdinalIgnoreCase) &&
            !text.Contains("won",     StringComparison.OrdinalIgnoreCase)) return;

        var bids = characterDb.GetBidsByCharacter(charKey);
        if (bids.Count == 0) return;

        foreach (var bid in bids)
            characterDb.DeleteBid(bid.Id);

        Notify("Lottery concluded, bid(s) removed.");
        log.Debug("HousingLottery: Removed {Count} bid(s) for {Key} on lottery conclusion message.", bids.Count, charKey);
    }

    private static void Notify(string msg) => Toasts.Show("Lottery tracker", msg);

    public void Dispose()
    {
        addonLifecycle.UnregisterListener(OnAddon, OnAddonFinalize, OnBidConfirmSetup, OnResultYesnoSetup, OnResultYesnoFinalize);
        if (resultYesHandle != null) { addonEventManager.RemoveEvent(resultYesHandle); resultYesHandle = null; }
        chatGui.ChatMessage -= OnChatMessage;
    }
}
