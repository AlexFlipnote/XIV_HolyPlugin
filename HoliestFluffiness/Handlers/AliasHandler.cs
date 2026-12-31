using System;
using System.Collections.Generic;
using System.Linq;
using Dalamud.Game.Command;
using Dalamud.Plugin.Services;
using Lumina.Excel.Sheets;

namespace HoliestFluffiness.Handlers;

// User-made commands that run one or more others, a line per frame plus any waits
public sealed class AliasHandler : IDisposable
{
    private sealed class Run(string name, List<AliasStep> steps)
    {
        public readonly string          Name  = name;
        public readonly List<AliasStep> Steps = steps;
        public int      Next;
        public DateTime ResumeAt;
        public bool     Cancelled;
    }

    private readonly Configuration   config;
    private readonly ICommandManager commandManager;
    private readonly IDataManager    dataManager;
    private readonly IFramework      framework;
    private readonly IClientState    clientState;
    private readonly ICondition      condition;
    private readonly IChatGui        chatGui;

    private readonly Dictionary<string, CommandInfo> registered = [];
    private readonly HashSet<string> taken = [];
    private readonly List<Run> runs = [];
    private HashSet<string>? gameCommands;
    private bool started;
    private bool executing;

    public AliasHandler(Configuration config, ICommandManager commandManager, IDataManager dataManager, IFramework framework,
        IClientState clientState, ICondition condition, IChatGui chatGui)
    {
        this.config         = config;
        this.commandManager = commandManager;
        this.dataManager    = dataManager;
        this.framework      = framework;
        this.clientState    = clientState;
        this.condition      = condition;
        this.chatGui        = chatGui;

        config.Saved       += Sync;
        framework.Update   += OnUpdate;
        clientState.Logout += OnLogout;
    }

    // Working aliases, for /hhelp
    public IEnumerable<(string Name, CommandInfo Info)> Commands => registered.Select(r => (r.Key, r.Value));

    // Call once our own commands are registered, so an alias can't grab one of their names
    public void Start()
    {
        started = true;
        Sync();
    }

    // Matches the registered commands to the config. Also retries names another plugin had taken.
    public void Sync()
    {
        if (!started) return;

        var wanted = new Dictionary<string, string>();
        foreach (var alias in config.CommandAliases)
            if (config.AliasesEnabled && alias.Enabled && alias.Name.StartsWith('/'))
                wanted[alias.Name] = $"Alias: {string.Join(", then ", alias.Commands)}";

        foreach (var (name, info) in registered.ToList())
        {
            if (wanted.TryGetValue(name, out var help) && help == info.HelpMessage) continue;
            commandManager.RemoveHandler(name);
            registered.Remove(name);
        }

        foreach (var run in runs)
            if (!wanted.ContainsKey(run.Name)) run.Cancelled = true;

        taken.Clear();
        foreach (var (name, help) in wanted)
        {
            if (registered.ContainsKey(name)) continue;
            var info = new CommandInfo(OnAlias) { HelpMessage = help };
            // Checked first, or Dalamud logs an error on every settings save
            if (!commandManager.Commands.ContainsKey(name) && commandManager.AddHandler(name, info))
                registered[name] = info;
            else
                taken.Add(name);
        }
    }

    public bool IsTaken(string name) => taken.Contains(name);

    // Another plugin's or one of ours, but not an alias
    public bool IsPluginCommand(string name) => !registered.ContainsKey(name) && commandManager.Commands.ContainsKey(name);

    // The game looks at its own commands first, so an alias with one of these names would never run
    public bool IsGameCommand(string name)
    {
        gameCommands ??= dataManager.GetExcelSheet<TextCommand>()
            .SelectMany(c => new[] { c.Command, c.ShortCommand, c.Alias, c.ShortAlias })
            .Select(c => c.ExtractText())
            .Where(c => c.Length > 0)
            .ToHashSet(StringComparer.OrdinalIgnoreCase);
        return gameCommands.Contains(name);
    }

    private void OnAlias(string command, string args)
    {
        // Two aliases calling each other would go on forever
        if (executing)
        {
            chatGui.PrintError($"[HF] {command} was skipped, an alias can't run another alias.");
            return;
        }
        if (config.CommandAliases.FirstOrDefault(a => a.Enabled && a.Name == command) is not { } alias) return;

        // Running it again starts over, like a game macro
        foreach (var run in runs)
            if (run.Name == command) run.Cancelled = true;
        runs.Add(new Run(command, AliasScript.Build(alias.Commands, args)));
    }

    private void OnUpdate(IFramework fw)
    {
        if (runs.Count == 0 || Conditions.IsBetweenAreas(condition)) return;

        foreach (var run in runs)
        {
            if (run.Cancelled || run.Next >= run.Steps.Count || DateTime.UtcNow < run.ResumeAt) continue;
            var step = run.Steps[run.Next++];
            if (step.Command != null) Execute(step.Command);
            run.ResumeAt = DateTime.UtcNow + step.Wait;
        }
        runs.RemoveAll(r => r.Cancelled || r.Next >= r.Steps.Count);
    }

    private void Execute(string command)
    {
        // Without the slash it would be said out loud in chat, yikes
        if (!command.StartsWith('/')) return;
        if (AliasScript.IsTooLong(command))
        {
            chatGui.PrintError($"[HF] Skipped {AliasScript.FirstWord(command)}, the line is too long for the game.");
            return;
        }

        executing = true;
        try { GameCommands.Execute(command); }
        finally { executing = false; }
    }

    private void OnLogout(int type, int code)
    {
        foreach (var run in runs) run.Cancelled = true;
    }

    public void Dispose()
    {
        config.Saved       -= Sync;
        framework.Update   -= OnUpdate;
        clientState.Logout -= OnLogout;
        foreach (var name in registered.Keys)
            commandManager.RemoveHandler(name);
        registered.Clear();
        runs.Clear();
    }
}
