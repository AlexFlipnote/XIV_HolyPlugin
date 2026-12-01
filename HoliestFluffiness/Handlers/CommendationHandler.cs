using System;
using Dalamud.Plugin.Services;
using FFXIVClientStructs.FFXIV.Client.Game.UI;

namespace HoliestFluffiness.Handlers;

public sealed class CommendationHandler : IDisposable
{
    private readonly Configuration configuration;
    private readonly IClientState  clientState;
    private readonly IFramework    framework;
    private readonly IPartyList    partyList;

    private short lastCommendationCount = -1;
    private int   currentPartySize;
    private int   largestPartySize;
    private int   lastAreaPartySize;
    private long  nextPartyPollMs;

    private const long PartyPollIntervalMs = 1000;


    public CommendationHandler(Configuration configuration, IClientState clientState, IFramework framework, IPartyList partyList)
    {
        this.configuration = configuration;
        this.clientState   = clientState;
        this.framework     = framework;
        this.partyList     = partyList;

        clientState.Login            += OnLogin;
        clientState.Logout           += OnLogout;
        clientState.TerritoryChanged += OnTerritoryChanged;
        framework.Update             += OnUpdate;

        if (clientState.IsLoggedIn) OnLogin();
    }

    private void OnLogin()
    {
        lastCommendationCount = -1;
        currentPartySize = largestPartySize = lastAreaPartySize = Math.Max(partyList.Length, 1);
    }

    // Without this the previous character's count survives and falsely triggers on the next
    // character's first zone change.
    private void OnLogout(int type, int code)
    {
        lastCommendationCount = -1;
        currentPartySize = largestPartySize = lastAreaPartySize = 1;
    }

    private void OnUpdate(IFramework fw)
    {
        if (!clientState.IsLoggedIn) return;
        // Party size only matters at the next territory change, so once a second is plenty
        var nowMs = Environment.TickCount64;
        if (nowMs < nextPartyPollMs) return;
        nextPartyPollMs = nowMs + PartyPollIntervalMs;
        currentPartySize = Math.Max(partyList.Length, 1);
        if (currentPartySize > largestPartySize) largestPartySize = currentPartySize;
    }

    // Bigger fanfare the larger the share of the matchmade party that commended you
    private void PlayCommendationSound(int count, int matchmadePlayers)
    {
        var norm = count / (float)matchmadePlayers;
        var (path, file, volume) =
            count == 7     ? (configuration.CommendationAllSevenPath,    "all-seven.mp3",    configuration.CommendationAllSevenVolume) :
            norm > 2f / 3f ? (configuration.CommendationThreeThirdsPath, "three-thirds.mp3", configuration.CommendationThreeThirdsVolume) :
            norm > 1f / 3f ? (configuration.CommendationTwoThirdsPath,   "two-thirds.mp3",   configuration.CommendationTwoThirdsVolume) :
                             (configuration.CommendationOneThirdPath,    "one-third.mp3",    configuration.CommendationOneThirdVolume);
        SoundEngine.PlayConfigured(path, "Sounds/Congratulations/" + file, volume);
    }

    private void OnTerritoryChanged(uint territory)
    {
        if (!clientState.IsLoggedIn) return;
        var current = GetCommendations();
        if (lastCommendationCount >= 0 && current > lastCommendationCount && configuration.CommendationEnabled)
            PlayCommendationSound(current - lastCommendationCount, Math.Max(largestPartySize - lastAreaPartySize, 1));
        lastCommendationCount = current;
        lastAreaPartySize     = currentPartySize;
        currentPartySize      = Math.Max(partyList.Length, 1);
        largestPartySize      = currentPartySize;
    }

    private static unsafe short GetCommendations() => PlayerState.Instance()->PlayerCommendations;

    public void Dispose()
    {
        clientState.Login            -= OnLogin;
        clientState.Logout           -= OnLogout;
        clientState.TerritoryChanged -= OnTerritoryChanged;
        framework.Update             -= OnUpdate;
    }
}
