using System;
using System.Collections.Generic;
using System.Linq;
using Dalamud.Plugin;
using Dalamud.Plugin.Ipc;
using Dalamud.Plugin.Services;

namespace HoliestFluffiness.Handlers;

// Something to find in Wotsit, and what picking it does
public sealed record WotsitEntry(string Title, Action Run, bool LowPriority = false);

// Puts our commands and settings in the Wotsit plugin's search, each behind its own toggle
public sealed class WotsitHandler : IDisposable
{
    public const string PluginName = "Dalamud.FindAnything"; // what Wotsit is called internally

    private const uint IconId      = 90460; // closest thing to our logo, Wotsit only takes game icons
    private const int  SyncDelayMs = 1000;

    // Wotsit has no priorities, but a match loses a point per character before it, so junk in front it is
    private static readonly string LowPriorityPadding = new('|', 20);

    private readonly Configuration           config;
    private readonly IDalamudPluginInterface pluginInterface;
    private readonly IFramework              framework;
    private readonly IPluginLog              log;

    private readonly ICallGateSubscriber<string, string, string, uint, string> register;
    private readonly ICallGateSubscriber<string, bool>                         unregisterAll;
    private readonly ICallGateSubscriber<bool>                                 isAvailable;
    private readonly ICallGateSubscriber<bool>                                 available;
    private readonly ICallGateSubscriber<string, bool>                         invoke;

    private readonly Dictionary<string, Action> actions = [];
    private List<string> registered = [];
    private Func<IEnumerable<WotsitEntry>>? getEntries;
    private long? syncAt;

    public WotsitHandler(Configuration config, IDalamudPluginInterface pluginInterface, IFramework framework, IPluginLog log)
    {
        this.config          = config;
        this.pluginInterface = pluginInterface;
        this.framework       = framework;
        this.log             = log;

        register      = pluginInterface.GetIpcSubscriber<string, string, string, uint, string>("FA.RegisterWithSearch");
        unregisterAll = pluginInterface.GetIpcSubscriber<string, bool>("FA.UnregisterAll");
        isAvailable   = pluginInterface.GetIpcSubscriber<bool>("FA.IsAvailable");
        available     = pluginInterface.GetIpcSubscriber<bool>("FA.Available");
        invoke        = pluginInterface.GetIpcSubscriber<string, bool>("FA.Invoke");

        available.Subscribe(OnWotsitLoaded);
        invoke.Subscribe(OnInvoke);
        config.Saved     += RequestSync;
        framework.Update += OnUpdate;
    }

    // As of the last settings change, asking every frame would be a waste
    public bool IsConnected { get; private set; }

    private bool Enabled => config.WotsitCommandsEnabled || config.WotsitSettingsEnabled;

    // Entries go in the order given: Wotsit stops after about 25 matches per plugin, so the best ones come first
    public void Start(Func<IEnumerable<WotsitEntry>> entries)
    {
        getEntries = entries;
        RequestSync();
    }

    // Waits a moment, as a setting that was just switched on can make more of them show up
    public void RequestSync()
    {
        IsConnected = Enabled && AskAvailable();
        syncAt      = Environment.TickCount64 + SyncDelayMs;
    }

    // It forgets everyone's entries when it reloads
    private void OnWotsitLoaded()
    {
        Forget();
        RequestSync();
    }

    private void OnUpdate(IFramework _)
    {
        if (syncAt is not { } at || Environment.TickCount64 < at) return;
        syncAt = null;
        Sync();
    }

    private void Sync()
    {
        if (getEntries == null) return;
        var entries = Enabled ? getEntries().ToList() : [];
        var titles  = entries.Select(e => e.Title).ToList();
        if (titles.SequenceEqual(registered) || !AskAvailable()) return;

        try
        {
            unregisterAll.InvokeFunc(pluginInterface.InternalName);
            Forget();
            foreach (var entry in entries)
            {
                var search = entry.LowPriority ? LowPriorityPadding + entry.Title : entry.Title;
                actions[register.InvokeFunc(pluginInterface.InternalName, entry.Title, search, IconId)] = entry.Run;
            }
            registered = titles;
            log.Debug("Wotsit: registered {Count} entries", titles.Count);
        }
        catch (Exception ex)
        {
            log.Warning(ex, "Wotsit: could not register entries.");
        }
    }

    private void Forget()
    {
        actions.Clear();
        registered = [];
    }

    // Every plugin gets every pick, so most of these aren't ours. Next tick, as this runs inside Wotsit's own draw.
    private void OnInvoke(string guid)
    {
        if (actions.TryGetValue(guid, out var run)) framework.RunOnTick(run);
    }

    // Throws when Wotsit isn't loaded
    private bool AskAvailable()
    {
        try { return isAvailable.InvokeFunc(); }
        catch { return false; }
    }

    public void Dispose()
    {
        framework.Update -= OnUpdate;
        config.Saved     -= RequestSync;
        available.Unsubscribe(OnWotsitLoaded);
        invoke.Unsubscribe(OnInvoke);

        if (registered.Count == 0) return;
        try { unregisterAll.InvokeFunc(pluginInterface.InternalName); }
        catch { /* Wotsit left first */ }
    }
}
