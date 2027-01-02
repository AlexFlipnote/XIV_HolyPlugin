using System;
using System.Collections.Generic;
using System.Linq;
using Dalamud.Game.Command;
using HoliestFluffiness.Handlers;
using HoliestFluffiness.Windows;

namespace HoliestFluffiness;

// Chat commands: one table registered and removed in a loop (and listed by /hhelp), then the handlers
public sealed partial class Plugin
{
    private const string MediaCommand  = "/media";
    private const string NearbyCommand = "/nearby";

    private (string Name, CommandInfo Info)[] commands = [];

    private void RegisterCommands()
    {
        commands =
        [
            ("/hhelp", new CommandInfo((_, _) => commandListWindow.Toggle())
            {
                HelpMessage = "List every command. Also /hcmd."
            }),
            ("/hcmd", new CommandInfo((_, _) => commandListWindow.Toggle())
            {
                HelpMessage = "Alias for /hhelp.",
                ShowInHelp  = false,
            }),
            ("/hf", new CommandInfo(OnCommand)
            {
                HelpMessage = "Open settings. Pages and tools: /hf about, ping, foodcheck, notes, house, chr, hdebug."
            }),
            ("/hw", new CommandInfo(OnHwCommand)
            {
                HelpMessage = "Open the character list, or switch: /hw SEARCH, or /hw WORLD SLOT [DESTINATION] to also travel, e.g. /hw Ragnarok 2 fc. After a plot address, bid opens its placard; bid:fc or bid:private also enters the lottery."
            }),
            ("/hw+", new CommandInfo((_, args) => switcher.Cycle(+1, args))
            {
                HelpMessage = "Switch to the next character on this world. Add a destination to travel too, e.g. /hw+ fc."
            }),
            ("/hw-", new CommandInfo((_, args) => switcher.Cycle(-1, args))
            {
                HelpMessage = "Switch to the previous character on this world. Add a destination to travel too, e.g. /hw- fc."
            }),
            ("/ht", new CommandInfo(OnHtCommand)
            {
                HelpMessage = "Teleport to a saved address, e.g. /ht home (partial names work). Alone, toggles the address list. Needs Lifestream, and addresses enabled under Settings > Social."
            }),
            (NearbyCommand, new CommandInfo(OnNearbyCommand)
            {
                HelpMessage = "Toggle nearby players."
            }),
            ("/foodcheck", new CommandInfo((_, _) => foodCheckHandler.ForceCheck())
            {
                HelpMessage = "Run a food check on your party."
            }),
            ("/fates", new CommandInfo((_, _) => fateListWindow.Toggle())
            {
                HelpMessage = "Toggle active FATEs."
            }),
            ("/notes", new CommandInfo((_, _) => ToggleNotes())
            {
                HelpMessage = "Toggle notes. Needs notes enabled under Settings > Client."
            }),
            ("/pats", new CommandInfo((_, _) => TogglePats())
            {
                HelpMessage = "Toggle your pat, dote and hug totals. Needs tracking enabled under Settings > Social."
            }),
            ("/wardinfo", new CommandInfo(OnWardInfoCommand)
            {
                HelpMessage = "Open ward info anywhere, using data cached this session. Also /wi."
            }),
            ("/wi", new CommandInfo(OnWardInfoCommand)
            {
                HelpMessage = "Alias for /wardinfo.",
                ShowInHelp  = false,
            }),
            (MediaCommand, new CommandInfo(OnMediaCommand)
            {
                HelpMessage = "Open media controls, or use directly: /media toggle, play, pause, next, prev, now."
            }),
            ("/hchr", new CommandInfo(OnHchrCommand)
            {
                HelpMessage = "Show your character's settings folder, and copy settings to other characters. /hchr dir prints a link to it in chat."
            }),
            ("/hdebug", new CommandInfo((_, _) => processMonitorWindow.Toggle())
            {
                HelpMessage = "Toggle the performance monitor: plugin frame cost, CPU, GPU, memory, disk and network."
            }),
        ];
        foreach (var (name, info) in commands)
            CommandManager.AddHandler(name, info);
    }

    // Short names, the help texts are far too long for a search result. /hw+ and /hw- are left out on purpose:
    // one sloppy Enter and you're logging out
    private IEnumerable<(string Title, string Command, bool On)> WotsitCommands() =>
    [
        ("Toggle settings",            "/hf",         true),
        ("Open character list",        "/hw",         configuration.CharactersDbEnabled),
        ("Toggle address list",        "/ht",         configuration.AddressesEnabled),
        ("Toggle nearby players",      NearbyCommand, true),
        ("Run food check",             "/foodcheck",  true),
        ("Toggle active FATEs",        "/fates",      true),
        ("Toggle notes",               "/notes",      configuration.NotesEnabled),
        ("Toggle pat counter",         "/pats",       configuration.PatAny),
        ("Open ward info",             "/wardinfo",   configuration.WardInfoWindowEnabled),
        ("Toggle media controls",      MediaCommand,  configuration.MediaEnabled),
        ("Toggle character folder",    "/hchr",       true),
        ("Show house reminder",        "/hf house",   configuration.CharactersDbEnabled),
        ("Toggle ping chart",          "/hf ping",    true),
        ("Toggle performance monitor", "/hdebug",     true),
        ("Toggle command list",        "/hhelp",      true),
    ];

    private IEnumerable<WotsitEntry> WotsitEntries()
    {
        if (configuration.WotsitCommandsEnabled)
        {
            foreach (var (title, command, on) in WotsitCommands())
                if (on) yield return new WotsitEntry($"{title} ({command})", () => CommandManager.ProcessCommand(command));
            foreach (var (name, _) in aliasHandler.Commands)
                yield return new WotsitEntry($"Run alias {name}", () => CommandManager.ProcessCommand(name));
        }

        if (!configuration.WotsitSettingsEnabled) yield break;
        foreach (var entry in configWindow.VisibleSettings())
            yield return new WotsitEntry(ConfigWindow.LabelFor(entry), () => configWindow.OpenSetting(entry), LowPriority: true);
    }

    private void UnregisterCommands()
    {
        foreach (var (name, _) in commands)
            CommandManager.RemoveHandler(name);
    }

    private void OpenConfig(ConfigSection? section = null)
    {
        configWindow.IsOpen = true;
        if (section is { } s) configWindow.NavigateTo(s);
    }

    private void OnCommand(string command, string args)
    {
        switch (args.Trim().ToLowerInvariant())
        {
            case "about":             OpenConfig(ConfigSection.About); break;
            case "ping":              pingChartWindow.Toggle(); break;
            case "hdebug":            processMonitorWindow.Toggle(); break;
            case "foodcheck":         foodCheckHandler.ForceCheck(); break;
            case "notes":             ToggleNotes(); break;
            case "house" or "houses": houseReminderHandler.Show(); break;
            case "chr" or "chrdir":   characterFolderWindow.Toggle(); break;
            default:                  configWindow.Toggle(); break;
        }
    }

    // /hchr dir prints the folder to chat as a clickable link (gamepad friendly), anything else toggles the window
    private void OnHchrCommand(string command, string args)
    {
        if (args.Trim().Equals("dir", StringComparison.OrdinalIgnoreCase))
            characterFolderHandler.PrintToChat();
        else
            characterFolderWindow.Toggle();
    }

    private void OnHwCommand(string command, string args)
    {
        var trimmed = args.Trim();
        if (string.IsNullOrEmpty(trimmed))
        {
            OpenConfig(ConfigSection.Characters);
            return;
        }

        // world, index, and (optionally) a Lifestream destination string
        var parts = trimmed.Split(' ', 3, StringSplitOptions.RemoveEmptyEntries);
        if (parts.Length == 1)
        {
            var query = parts[0];
            var matches = characterDb.GetAll()
                .Where(r => r.Name.Contains(query, StringComparison.OrdinalIgnoreCase) ||
                            r.World.Contains(query, StringComparison.OrdinalIgnoreCase))
                .ToList();
            if (matches.Count == 1)
                switcher.SwitchTo(matches[0].Name, matches[0].World);
            else if (matches.Count == 0)
                ChatGui.PrintError($"[HF] No character matching '{query}'.");
            else
                ChatGui.PrintError($"[HF] Ambiguous: {string.Join(", ", matches.Select(r => $"{r.Name}@{r.World}"))}");
        }
        else if (int.TryParse(parts[1], out int slot) && slot >= 1 && slot <= GameConstants.MaxCharacterSlots)
        {
            var world = WorldResolver.Resolve(parts[0], DataManager) ?? parts[0];
            var rec = characterDb.GetByWorldAndSlot(world, slot);
            if (rec == null)
            {
                ChatGui.PrintError($"[HF] No character in slot {slot} on world '{world}'.");
                return;
            }

            var destination = parts.Length >= 3 ? parts[2].Trim() : null;
            var bid = HwCommandLine.TrySplitBid(ref destination, out var bidType, out var bidError);
            if (bidError != null)
            {
                ChatGui.PrintError($"[HF] {bidError}");
                return;
            }
            if (bid && string.IsNullOrEmpty(destination))
            {
                ChatGui.PrintError("[HF] bid needs a plot address before it, e.g. /hw Ragnarok 2 lavender 11 15 bid:fc");
                return;
            }

            placardBidHandler.Stop();
            if (string.IsNullOrEmpty(destination))
                switcher.SwitchTo(rec.Name, rec.World);
            else
                switcher.GoToDestination(rec, destination, bid ? $"Bidding: {HwCommandLine.BidLabel(bidType)}" : null);

            if (bid) placardBidHandler.Start(destination!, bidType);
        }
        else
        {
            ChatGui.PrintError("[HF] Usage: /hw WORLD INDEX [DESTINATION] [bid[:fc|:private]]  (e.g. /hw Ragnarok 2, /hw Ragnarok 2 fc, /hw Ragnarok 2 mist 5 30 bid:fc)");
        }
    }

    private void OnHtCommand(string command, string args)
    {
        if (!configuration.AddressesEnabled)
        {
            ChatGui.PrintError("[HF] Addresses are off, enable \"Enable addresses\" under Settings > Social first.");
            return;
        }

        var query = args.Trim();
        if (query.Length == 0)
        {
            addressWindow.Toggle();
            return;
        }

        if (!LifestreamIpc.IsLoaded())
        {
            ChatGui.PrintError("[HF] /ht needs Lifestream installed and loaded.");
            return;
        }

        addressTravelHandler.TravelByName(query);
    }

    private void ToggleNotes()
    {
        if (!configuration.NotesEnabled)
        {
            ChatGui.PrintError("[HF] Notes are off, enable \"Enable notes\" under Settings > Client first.");
            return;
        }
        notesWindow.Toggle();
    }

    private void TogglePats()
    {
        if (!configuration.PatAny)
        {
            ChatGui.PrintError("[HF] Nothing is tracked, enable \"Track pats\" under Settings > Social first.");
            return;
        }
        patWindow.Toggle();
    }

    private void OnWardInfoCommand(string command, string args)
    {
        if (!configuration.WardInfoWindowEnabled)
        {
            ChatGui.PrintError("[HF] Ward Info is disabled - enable \"Show ward info panel\" under Settings > Indicators first.");
            return;
        }
        wardInfoWindow.ShowStandalone();
    }

    private void OnNearbyCommand(string command, string args)
    {
        if (ClientState.IsPvP)
        {
            ChatGui.Print("Nope, you cannot check nearby people while batteling in PvP, no cheating~");
            return;
        }
        nearbyWindow.Toggle();
    }

    private void OnMediaCommand(string command, string args)
    {
        if (!configuration.MediaEnabled)
        {
            ChatGui.PrintError("[HF] Media controls are disabled - enable \"Enable media controls\" under Settings > Client first.");
            return;
        }
        if (!mediaHandler.IsAvailable)
        {
            ChatGui.PrintError("[HF] Windows media sessions are not available on this system.");
            return;
        }

        var sub = args.Trim().ToLowerInvariant();
        if (sub.Length == 0)
        {
            mediaWindow.Toggle();
            return;
        }

        // Worker may be asleep with a stale snapshot; controls go straight to it, only "now" needs data
        var song = mediaHandler.Current;
        if (song == null && sub is "now" or "np" or "song")
        {
            ChatGui.PrintError("[HF] Nothing is playing right now.");
            return;
        }

        switch (sub)
        {
            case "toggle" or "pp":
                mediaHandler.Send(MediaAction.TogglePlayPause);
                break;
            case "play":
                mediaHandler.Send(MediaAction.Play);
                break;
            case "pause" or "stop":
                mediaHandler.Send(MediaAction.Pause);
                break;
            case "next" or "skip":
                mediaHandler.Send(MediaAction.Next);
                break;
            case "prev" or "previous" or "back":
                mediaHandler.Send(MediaAction.Previous);
                break;
            case "now" or "np" or "song":
                var time = song!.HasTimeline ? $" [{song.TimeText}]" : "";
                ChatGui.Print($"[HF] {(song.IsPlaying ? "Now playing" : "Paused")}: {song.Display}{time} ({song.AppName})");
                break;
            default:
                ChatGui.Print("[HF] Usage: /media [toggle|play|pause|next|prev|now], or just /media for the controls window");
                break;
        }
    }
}
