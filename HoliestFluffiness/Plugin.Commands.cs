using System;
using System.Linq;
using Dalamud.Game.Command;
using HoliestFluffiness.Handlers;
using HoliestFluffiness.Windows;

namespace HoliestFluffiness;

// Chat commands: one table registered and removed in a loop, then the handlers
public sealed partial class Plugin
{
    private const string MediaCommand  = "/media";
    private const string NearbyCommand = "/nearby";

    private (string Name, CommandInfo Info)[] commands = [];

    private void RegisterCommands()
    {
        commands =
        [
            ("/hf", new CommandInfo(OnCommand)
            {
                HelpMessage = "Open The Holiest Fluffiness settings. Use '/hf about' for the about page, '/hf ping' for the ping chart, '/hf foodcheck' to run a food check, '/hf notes' (or '/notes') to open the notes window, '/hf house' for the private house reminder, '/hf chr' (or '/hchr') for the character settings folder."
            }),
            ("/hw", new CommandInfo(OnHwCommand)
            {
                HelpMessage = "Open the character list. /hw SEARCH fuzzy-finds a character, /hw WORLD INDEX switches to a slot, and /hw WORLD INDEX DESTINATION also travels after login (e.g. /hw Ragnarok 2 fc, or /hw Ragnarok 2 mist 5 30). Add \"bid\" after a plot address to open its placard on arrival, or \"bid:fc\" / \"bid:private\" to also enter its lottery."
            }),
            ("/hw+", new CommandInfo((_, args) => switcher.Cycle(+1, args))
            {
                HelpMessage = "Switch to the next character on your current world (cycles through slots 1-8). An optional trailing DESTINATION also travels after login, e.g. /hw+ fc."
            }),
            ("/hw-", new CommandInfo((_, args) => switcher.Cycle(-1, args))
            {
                HelpMessage = "Switch to the previous character on your current world (cycles through slots 1-8). An optional trailing DESTINATION also travels after login, e.g. /hw- fc."
            }),
            ("/ht", new CommandInfo(OnHtCommand)
            {
                HelpMessage = "Teleport to a saved address by name; partial names work (e.g. /ht home). /ht alone opens the Addresses list. Needs the character database and Lifestream."
            }),
            (NearbyCommand, new CommandInfo(OnNearbyCommand)
            {
                HelpMessage = "Toggle the Nearby Players window."
            }),
            ("/foodcheck", new CommandInfo((_, _) => foodCheckHandler.ForceCheck())
            {
                HelpMessage = "Run a food check on the current party (alias for /hf foodcheck)."
            }),
            ("/fates", new CommandInfo((_, _) => fateListWindow.Toggle())
            {
                HelpMessage = "Toggle the Active FATEs window."
            }),
            ("/notes", new CommandInfo((_, _) => notesWindow.Toggle())
            {
                HelpMessage = "Toggle the Notes window."
            }),
            ("/wardinfo", new CommandInfo(OnWardInfoCommand)
            {
                HelpMessage = "Show a resizable, standalone Ward Info window (usable anywhere, browses cached data from this session). Close it with its own close button."
            }),
            ("/wi", new CommandInfo(OnWardInfoCommand)
            {
                HelpMessage = "Alias for /wardinfo.",
                ShowInHelp  = false,
            }),
            (MediaCommand, new CommandInfo(OnMediaCommand)
            {
                HelpMessage = "Open the media controls window for what is playing on your PC. /media toggle, play, pause, next, prev or now (prints the current song) work directly."
            }),
            ("/hchr", new CommandInfo(OnHchrCommand)
            {
                HelpMessage = "Show your character's FFXIV_CHR settings folder, with copy and open buttons. /hchr dir prints the path to chat as a link that opens it. With the character database on, it can also copy keybinds, HUD layout, hotbars and more to your other characters."
            }),
            ("/hdebug", new CommandInfo((_, _) => processMonitorWindow.Toggle())
            {
                HelpMessage = "Toggle hdebug: per-plugin frame cost, frame spikes, CPU/GPU/VRAM, threads, injected DLLs, disk, network and memory. Also '/hf hdebug'."
            }),
        ];
        foreach (var (name, info) in commands)
            CommandManager.AddHandler(name, info);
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
            case "notes":             notesWindow.Toggle(); break;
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
            var bid = TrySplitBid(ref destination, out var bidType, out var bidError);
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
                switcher.GoToDestination(rec, destination, bid ? $"Bidding: {BidLabel(bidType)}" : null);

            if (bid) placardBidHandler.Start(destination!, bidType);
        }
        else
        {
            ChatGui.PrintError("[HF] Usage: /hw WORLD INDEX [DESTINATION] [bid[:fc|:private]]  (e.g. /hw Ragnarok 2, /hw Ragnarok 2 fc, /hw Ragnarok 2 mist 5 30 bid:fc)");
        }
    }

    private static string BidLabel(BidType? type) => type switch
    {
        BidType.FC      => "Free Company",
        BidType.Private => "Private",
        _               => "Open placard only",
    };

    // Takes a trailing "bid", "bid:fc" or "bid:private" ("=" works too) off the destination. The buyer type is
    // null for a plain "bid", which only opens the placard. error is set for a bid word with an unknown type.
    private static bool TrySplitBid(ref string? destination, out BidType? bidType, out string? error)
    {
        bidType = null;
        error   = null;
        if (string.IsNullOrEmpty(destination)) return false;

        var words = destination.Split(' ', StringSplitOptions.RemoveEmptyEntries).ToList();
        var parts = words[^1].ToLowerInvariant().Split([':', '='], 2);
        if (parts[0] != "bid") return false;

        if (parts.Length == 2)
        {
            bidType = parts[1] switch
            {
                "fc" or "freecompany" or "company"     => BidType.FC,
                "private" or "priv" or "personal" or "p" => BidType.Private,
                _ => null,
            };
            if (bidType == null)
            {
                error = $"Unknown bid type '{parts[1]}', use bid:fc or bid:private.";
                return true;
            }
        }

        words.RemoveAt(words.Count - 1);
        destination = string.Join(' ', words);
        return true;
    }

    private void OnHtCommand(string command, string args)
    {
        if (!configuration.CharactersDbEnabled || !configuration.AddressesEnabled)
        {
            ChatGui.PrintError("[HF] Addresses are off, enable \"Enable addresses\" under Settings > Database first.");
            return;
        }

        var query = args.Trim();
        if (query.Length == 0)
        {
            OpenConfig(ConfigSection.Addresses);
            return;
        }

        if (!LifestreamIpc.IsLoaded())
        {
            ChatGui.PrintError("[HF] /ht needs Lifestream installed and loaded.");
            return;
        }

        addressTravelHandler.TravelByName(query);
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
