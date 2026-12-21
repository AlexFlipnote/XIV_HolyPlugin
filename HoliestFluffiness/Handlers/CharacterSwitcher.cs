using System;
using System.Linq;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using Dalamud.Game.Chat;
using Dalamud.Plugin.Services;
using HoliestFluffiness.Windows;

namespace HoliestFluffiness.Handlers;

// Switching characters through Lifestream, optionally travelling somewhere once logged in, and the login
// sequence that runs after every login (character info, accessory, the pending teleport, periodic updates).
public sealed class CharacterSwitcher : IDisposable
{
    // The "Shirogane, Ward 7" zone announcement after logging in
    private static readonly Regex LoginZoneRx =
        new($@"^({string.Join("|", HousingDistricts.Names.Select(Regex.Escape))}), Ward (\d+)$", RegexOptions.Compiled);

    // Disconnect codes after which no-kill logs straight back in
    private static readonly int[] ReconnectLogoutCodes = [90001, 90002, 90006, 90007];

    private readonly Configuration    config;
    private readonly CharacterDb      characterDb;
    private readonly LoginInfoHandler loginInfoHandler;
    private readonly LoginInfoWindow  loginInfoWindow;
    private readonly AccessoryHandler accessoryHandler;
    private readonly NoKillHandler    noKillHandler;
    private readonly IFramework       framework;
    private readonly IClientState     clientState;
    private readonly IObjectTable     objectTable;
    private readonly ICondition       condition;
    private readonly IChatGui         chatGui;
    private readonly ICommandManager  commandManager;
    private readonly IPluginLog       log;

    private CancellationTokenSource? loginCts;
    private readonly object ctsLock = new();
    private string? pendingLifestreamArgs;
    // An extra line for the switch toast, such as the /hw bid type
    private string? pendingToastNote;
    private HousingBidRecord? pendingBid;

    // A reference so the pool-thread read in the login sequence can't see a half-written value
    private sealed record LoginZone(string District, int Ward);
    private volatile LoginZone? loginZone;
    // The zone announcement only matters right after login; outside that window chat lines skip the regex
    private long loginZoneUntilMs;

    // Polled by the house reminder every frame, so the plugin list and IPC are only asked twice a second
    private readonly Throttle busyCheck = new(500);
    private string? busyReason;

    public bool IsSwitching { get; private set; }

    // A teleport queued for after the next login that hasn't been sent to Lifestream yet, including the
    // pause between taking it and sending it while the accessory lands
    public bool HasPendingTeleport => Volatile.Read(ref pendingLifestreamArgs) != null || teleportInFlight;
    private volatile bool teleportInFlight;

    // The last GoToBid login found the character already in the bid's ward and sent no teleport
    public bool BidTeleportSkipped => bidTeleportSkipped;
    private volatile bool bidTeleportSkipped;

    // The last character seen logged in, for no-kill's automatic re-login
    public string? LastKnownName  { get; private set; }
    public string? LastKnownWorld { get; private set; }

    public CharacterSwitcher(Configuration config, CharacterDb characterDb, LoginInfoHandler loginInfoHandler,
        LoginInfoWindow loginInfoWindow, AccessoryHandler accessoryHandler, NoKillHandler noKillHandler,
        IFramework framework, IClientState clientState, IObjectTable objectTable, ICondition condition,
        IChatGui chatGui, ICommandManager commandManager, IPluginLog log)
    {
        this.config           = config;
        this.characterDb      = characterDb;
        this.loginInfoHandler = loginInfoHandler;
        this.loginInfoWindow  = loginInfoWindow;
        this.accessoryHandler = accessoryHandler;
        this.noKillHandler    = noKillHandler;
        this.framework        = framework;
        this.clientState      = clientState;
        this.objectTable      = objectTable;
        this.condition        = condition;
        this.chatGui          = chatGui;
        this.commandManager   = commandManager;
        this.log              = log;

        clientState.Login   += OnLogin;
        clientState.Logout  += OnLogout;
        chatGui.ChatMessage += OnChatMessage;
    }

    // ── Switching ─────────────────────────────────────────────────────────────

    // Next or previous slotted character on the current world. Trailing args are a Lifestream destination.
    public void Cycle(int direction, string args = "")
    {
        if (objectTable.LocalPlayer is not { } player) { chatGui.PrintError("[HF] Not logged in."); return; }

        var world = Player.WorldName(player);
        if (string.IsNullOrEmpty(world)) { chatGui.PrintError("[HF] Could not determine home world."); return; }

        var slotted = characterDb.GetByWorld(world).Where(r => r.Slot > 0).ToList();
        if (slotted.Count == 0) { chatGui.PrintError($"[HF] No characters with known slots found for {world}."); return; }

        var currentKey = Player.CharacterKey(player);
        int idx = slotted.FindIndex(r => r.Key == currentKey);
        if (idx < 0) idx = 0;

        int nextIdx = (idx + direction + slotted.Count) % slotted.Count;
        var next = slotted[nextIdx];

        // Everything after the +/- alias is treated as a Lifestream destination, same as /hw's trailing args
        var destination = args.Trim();
        if (string.IsNullOrEmpty(destination))
            SwitchTo(next.Name, next.World);
        else
            GoToDestination(next, destination);
    }

    public void GoToBid(CharacterRecord rec, HousingBidRecord bid)
    {
        bidTeleportSkipped = false;
        var args = $"{rec.World}, {bid.District}, ward {bid.Ward}, plot {bid.Plot}";

        if (Player.CurrentKey(objectTable) == rec.Key)
        {
            if (IsAlreadyInBidLocation(bid))
            {
                log.Debug("GoToBid: Already in {D} W{W}, skipping teleport.", bid.District, bid.Ward);
                return;
            }
            Teleport(args);
        }
        else
        {
            pendingLifestreamArgs = args;
            pendingBid            = bid;
            SwitchTo(rec.Name, rec.World);
        }
    }

    // Lifestream parses the destination and retries plot addresses with the current world prepended
    public void GoToDestination(CharacterRecord rec, string destination, string? toastNote = null)
    {
        bidTeleportSkipped = false;
        if (Player.CurrentKey(objectTable) == rec.Key)
        {
            Teleport(destination);
        }
        else
        {
            pendingLifestreamArgs = destination;
            pendingBid            = null; // a leftover bid would make the login sequence skip this teleport
            pendingToastNote      = toastNote;
            SwitchTo(rec.Name, rec.World);
        }
    }

    // Legacy records lack the "The" prefix on The Lavender Beds
    private bool IsAlreadyInBidLocation(HousingBidRecord bid) =>
        HousingDistricts.TerritoryIds.TryGetValue(HousingDistricts.Normalize(bid.District), out var expected) &&
        clientState.TerritoryType == expected;

    // Lifestream's own /li command, which understands addresses, aliases and plain place names
    public void Teleport(string args)
    {
        bidTeleportSkipped = false;
        try
        {
            commandManager.ProcessCommand($"/li {args}");
        }
        catch (Exception ex)
        {
            log.Error(ex, "Lifestream teleport failed: {Args}", args);
            chatGui.PrintError("[HF] Failed to teleport via Lifestream. Is Lifestream installed and loaded?");
        }
    }

    // async void (it's handed out as an Action), so nothing may escape: an unhandled exception here kills the game
    public async void SwitchTo(string name, string world)
    {
        IsSwitching = true;
        try
        {
            // Set by GoToDestination/GoToBid before switching, so the toast shows the full journey
            var destLabel = LifestreamDestination.Describe(Volatile.Read(ref pendingLifestreamArgs));
            var note      = Interlocked.Exchange(ref pendingToastNote, null);
            await loginInfoHandler.QuickSaveAsync();
            // IPC must be called on the framework thread; after the async save we may be on a pool thread
            await framework.RunOnFrameworkThread(() =>
            {
                Toasts.Show(
                    "Swap character",
                    destLabel == null
                        ? $"Switching to {name} ({world})"
                        : $"Switching to {name} ({world})\nDestination: {destLabel}" + (note == null ? "" : $"\n{note}")
                );
                LifestreamIpc.ChangeCharacter(name, world);
                loginInfoWindow.SetChangingState(name, world);
            });
        }
        catch (Exception ex)
        {
            IsSwitching = false;
            // Otherwise the next login, even a manual one, would run this failed switch's teleport
            Interlocked.Exchange(ref pendingLifestreamArgs, null);
            Interlocked.Exchange(ref pendingBid, null);
            log.Error(ex, "Failed during character switch to {Name}@{World}", name, world);
            try
            {
                await framework.RunOnFrameworkThread(() =>
                    chatGui.PrintError($"[HF] Failed to switch to {name}@{world}. Is Lifestream installed and loaded?"));
            }
            catch (Exception printEx) { log.Error(printEx, "Failed to report character switch error."); }
        }
    }

    // Why a switch or Lifestream trip can't start right now, or null when it can
    public string? BusyReason()
    {
        if (!busyCheck.Due()) return busyReason;
        busyReason =
            !LifestreamIpc.IsLoaded() ? "Needs Lifestream installed and loaded." :
            IsSwitching               ? "Switching characters, hold on." :
            LifestreamIpc.IsBusy()    ? "Lifestream is busy, wait for it to finish." :
            clientState.IsLoggedIn && Conditions.IsBetweenAreas(condition) ? "Wait for the loading screen to finish." :
            null;
        return busyReason;
    }

    // ── Login and logout ──────────────────────────────────────────────────────

    private void OnLogin()
    {
        loginZone        = null;
        loginZoneUntilMs = Environment.TickCount64 + 60_000;
        IsSwitching      = false;
        if (objectTable.LocalPlayer is { } player)
        {
            LastKnownName  = player.Name.TextValue;
            LastKnownWorld = Player.WorldName(player);
        }
        noKillHandler.ClearReconnecting();

        CancellationTokenSource newCts;
        lock (ctsLock)
        {
            Async.CancelAndDispose(ref loginCts);
            newCts   = new CancellationTokenSource();
            loginCts = newCts;
        }

        Task.Run(() => RunLoginSequenceAsync(newCts.Token), newCts.Token);
    }

    private void OnLogout(int type, int code)
    {
        lock (ctsLock) Async.CancelAndDispose(ref loginCts);

        if (config.NoKillEnabled && ReconnectLogoutCodes.Contains(code) &&
            !string.IsNullOrEmpty(LastKnownName) && !string.IsNullOrEmpty(LastKnownWorld))
            noKillHandler.SetAutoLoginTarget(LastKnownName, LastKnownWorld);
    }

    private void OnChatMessage(IHandleableChatMessage message)
    {
        if (loginZone != null || Environment.TickCount64 > loginZoneUntilMs) return;
        var m = LoginZoneRx.Match(message.Message.ToString());
        if (m.Success)
            loginZone = new LoginZone(m.Groups[1].Value, int.Parse(m.Groups[2].Value));
    }

    private async Task RunLoginSequenceAsync(CancellationToken token)
    {
        try
        {
            while (!token.IsCancellationRequested)
            {
                if (!await framework.RunOnFrameworkThread(() => Conditions.IsBetweenAreas(condition))) break;
                await Task.Delay(500, token);
            }

            token.ThrowIfCancellationRequested();

            await loginInfoHandler.RunAsync(token);
            var equipSent = await accessoryHandler.RunAsync(token);

            // Written on the framework thread; take-and-clear each in one step so a new request isn't lost or run twice
            var tp  = Interlocked.Exchange(ref pendingLifestreamArgs, null);
            var bid = Interlocked.Exchange(ref pendingBid, null);

            if (tp != null)
            {
                teleportInFlight = true;
                try
                {
                    // A /li fired while /fashion is still landing drops the accessory, so let it finish first
                    if (equipSent)
                    {
                        await accessoryHandler.WaitForEquipAsync(5000, token);
                        await Task.Delay(1000, token);
                    }

                    if (bid != null)
                    {
                        // Wait up to 2s for the "Shirogane, Ward 7" zone announcement chat line
                        var deadline = Environment.TickCount64 + 2000;
                        while (loginZone == null && Environment.TickCount64 < deadline && !token.IsCancellationRequested)
                            await Task.Delay(100, token);
                    }

                    var zone = loginZone;
                    if (bid != null && zone != null && HousingDistricts.Normalize(zone.District) == HousingDistricts.Normalize(bid.District) && zone.Ward == bid.Ward)
                    {
                        bidTeleportSkipped = true;
                        log.Debug("GoToBid: Already in {D} W{W} after login, skipping teleport.", bid.District, bid.Ward);
                    }
                    else
                        await framework.RunOnFrameworkThread(() => Teleport(tp));
                }
                finally { teleportInFlight = false; }
            }

            await loginInfoHandler.RunPeriodicUpdatesAsync(token);
        }
        catch (OperationCanceledException)
        {
            log.Debug("Login sequence cancelled.");
        }
        catch (Exception ex)
        {
            log.Error(ex, "Error in login sequence.");
        }
    }

    public void Dispose()
    {
        clientState.Login   -= OnLogin;
        clientState.Logout  -= OnLogout;
        chatGui.ChatMessage -= OnChatMessage;
        lock (ctsLock) Async.CancelAndDispose(ref loginCts);
    }
}
