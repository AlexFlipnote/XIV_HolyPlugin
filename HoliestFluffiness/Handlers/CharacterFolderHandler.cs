using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using Dalamud.Game.Text.SeStringHandling;
using Dalamud.Game.Text.SeStringHandling.Payloads;
using Dalamud.Plugin.Services;
using FFXIVClientStructs.FFXIV.Client.Game.UI;
using GameFramework = FFXIVClientStructs.FFXIV.Client.System.Framework.Framework;

namespace HoliestFluffiness.Handlers;

// A group of FFXIV_CHR files that are copied together, shown as one checkbox
public sealed record SettingsGroup(string Id, string Label, string Tooltip, bool DefaultOn, params string[] Files);

public sealed record CharacterFolder(string Key, string Name, string World, ulong ContentId, string Path, bool Exists)
{
    public string FolderName => $"FFXIV_CHR{ContentId:X16}";
}

// A database character as an import target. Folder is null until its content id is known.
public sealed record ImportTarget(CharacterRecord Character, CharacterFolder? Folder);

public sealed record FolderDetails(int FileCount, long TotalSize, DateTime? LastSavedUtc);

// Works out where the logged in character's FFXIV_CHR settings folder is, and copies chosen settings files
// from it into another character's folder. The game reads these files at login and writes them back at
// logout, so the logged in character is never an import target: its files get overwritten when it logs out.
public sealed class CharacterFolderHandler : IDisposable
{
    private readonly Throttle poll = new(2000);
    private const long CacheMs        = 2000;
    private const int  MaxBackups     = 10;

    public static readonly SettingsGroup[] Groups =
    [
        new("keybinds", "Keybinds",         "Every keyboard shortcut (KEYBIND.DAT).", true, "KEYBIND.DAT"),
        new("controls", "Controls",         "Keyboard, mouse and gamepad settings from Character Configuration (CONTROL0.DAT, CONTROL1.DAT).", true, "CONTROL0.DAT", "CONTROL1.DAT"),
        new("config",   "Character config", "The rest of Character Configuration: UI, nameplates, chat, etc (COMMON.DAT).", true, "COMMON.DAT"),
        new("hud",      "HUD layout",       "HUD layouts and window positions (ADDON.DAT).", true, "ADDON.DAT"),
        new("chat",     "Chat log filters", "Chat tabs and what shows in each (LOGFLTR.DAT).", true, "LOGFLTR.DAT"),
        new("hotbars",  "Hotbars",          "Hotbar contents and settings (HOTBAR.DAT). Actions the target has not unlocked show greyed out.", false, "HOTBAR.DAT"),
        new("macros",   "Macros",           "Individual macros (MACRO.DAT). Shared macros are already the same on every character.", false, "MACRO.DAT"),
    ];

    private readonly Configuration config;
    private readonly CharacterDb characterDb;
    private readonly IFramework framework;
    private readonly IClientState clientState;
    private readonly IObjectTable objectTable;
    private readonly IPluginLog log;
    private readonly IChatGui chatGui;
    private readonly string backupRoot;

    // Chat link that opens the folder last printed by PrintToChat
    private const uint OpenFolderLinkId = 1;
    private readonly DalamudLinkPayload openFolderLink;
    private string? linkPath;

    private volatile string? gameUserPath;

    // Read on the framework thread, used by the draw thread
    private volatile CharacterFolder? current;
    private string? storedKey;

    private IReadOnlyList<CharacterRecord>? targetsSource;
    private int     targetsIdsVersion = -1;
    private string? targetsCurrentKey;
    private long    targetsBuiltMs;
    private List<ImportTarget> targetsCache = [];

    private string? detailsPath;
    private long detailsBuiltMs;
    private FolderDetails? detailsCache;

    private const long ResultShowMs = 3000;

    private string? lastResult;
    private long    lastResultAtMs;

    public bool Busy { get; private set; }
    public bool LastResultFailed { get; private set; }

    // The import outcome, shown for a few seconds and then dropped
    public string? LastResult => lastResult != null && Environment.TickCount64 - lastResultAtMs < ResultShowMs ? lastResult : null;

    private void SetResult(string text, bool failed)
    {
        LastResultFailed = failed;
        lastResultAtMs   = Environment.TickCount64;
        lastResult       = text;
    }
    public string BackupRoot => backupRoot;
    public CharacterFolder? Current => current;

    public CharacterFolderHandler(Configuration config, CharacterDb characterDb, IFramework framework,
        IClientState clientState, IObjectTable objectTable, IPluginLog log, IChatGui chatGui, string configDirectory)
    {
        this.config = config;
        this.characterDb   = characterDb;
        this.framework     = framework;
        this.clientState   = clientState;
        this.objectTable   = objectTable;
        this.log           = log;
        this.chatGui       = chatGui;
        backupRoot         = Path.GetFullPath(Path.Combine(configDirectory, "chr_backups"));

        framework.Update   += OnFrameworkUpdate;
        clientState.Logout += OnLogout;

        openFolderLink = chatGui.AddChatLinkHandler(OpenFolderLinkId, (_, _) =>
        {
            if (linkPath != null) OpenInExplorer(linkPath);
        });
    }

    // The game's own path once read, else the default install location
    private string UserPath => gameUserPath ?? Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments), "My Games", "FINAL FANTASY XIV - A Realm Reborn");

    private CharacterFolder Folder(string key, string name, string world, ulong contentId)
    {
        var path = Path.Combine(UserPath, $"FFXIV_CHR{contentId:X16}");
        return new CharacterFolder(key, name, world, contentId, path, Directory.Exists(path));
    }

    // Every database character except the logged in one, by world then character select slot
    public IReadOnlyList<ImportTarget> GetTargets()
    {
        var all     = characterDb.GetAllCached();
        var version = characterDb.ContentIdsVersion;
        var curKey  = current?.Key;
        var now     = Environment.TickCount64;
        if (ReferenceEquals(all, targetsSource) && version == targetsIdsVersion && curKey == targetsCurrentKey &&
            now - targetsBuiltMs < CacheMs)
            return targetsCache;

        var ids = characterDb.GetAllContentIds();
        targetsCache = [.. all
            .Where(r => r.Key != curKey)
            .OrderBy(r => r.World).ThenBy(r => r.SlotSortKey).ThenBy(r => r.Name)
            .Select(r => new ImportTarget(r, ids.TryGetValue(r.Key, out var cid) ? Folder(r.Key, r.Name, r.World, cid) : null))];
        targetsSource     = all;
        targetsIdsVersion = version;
        targetsCurrentKey = curKey;
        targetsBuiltMs    = now;
        return targetsCache;
    }

    public FolderDetails GetDetails(string path)
    {
        var now = Environment.TickCount64;
        if (detailsCache != null && detailsPath == path && now - detailsBuiltMs < CacheMs) return detailsCache;

        var count = 0;
        var size  = 0L;
        DateTime? last = null;
        try
        {
            if (Directory.Exists(path))
            {
                foreach (var f in new DirectoryInfo(path).EnumerateFiles())
                {
                    count++;
                    size += f.Length;
                    if (last == null || f.LastWriteTimeUtc > last) last = f.LastWriteTimeUtc;
                }
            }
        }
        catch (Exception ex)
        {
            log.Debug(ex, "Character folder: listing {Path} failed.", path);
        }

        detailsCache   = new FolderDetails(count, size, last);
        detailsPath    = path;
        detailsBuiltMs = now;
        return detailsCache;
    }

    public void OpenInExplorer(string path)
    {
        try
        {
            Process.Start(new ProcessStartInfo("explorer.exe", $"\"{path}\"") { UseShellExecute = true });
        }
        catch (Exception ex)
        {
            log.Warning(ex, "Character folder: could not open {Path}.", path);
        }
    }

    // Prints the current character's folder path to chat as a link that opens it, like the game's own /chrdir
    public void PrintToChat()
    {
        if (current is not { } c)
        {
            chatGui.PrintError("[HF] Log in to a character to see their settings folder.");
            return;
        }

        var builder = new SeStringBuilder().AddText("[HF] Character folder:").Add(NewLinePayload.Payload);
        if (c.Exists)
        {
            linkPath = c.Path;
            builder.AddUiForeground(500)
                   .Add(openFolderLink)
                   .AddText(c.Path)
                   .Add(RawPayload.LinkTerminator)
                   .AddUiForegroundOff();
        }
        else
        {
            builder.AddText($"{c.Path} (does not exist yet)");
        }
        chatGui.Print(builder.Build());
    }

    // Copies the chosen groups from the logged in character into target on a pool thread. The target's
    // current files are backed up first, under the plugin config folder, keeping the newest few.
    public void Import(IReadOnlyList<CharacterFolder> targets, IReadOnlyList<SettingsGroup> groups)
    {
        var source = current;
        if (Busy || source == null || groups.Count == 0) return;
        targets = [.. targets.Where(t => t.ContentId != source.ContentId)];
        if (targets.Count == 0) return;

        Busy       = true;
        lastResult = null;
        var files  = groups.SelectMany(g => g.Files).ToArray();

        Task.Run(() =>
        {
            var failed = new List<string>();
            try
            {
                foreach (var target in targets)
                {
                    try
                    {
                        CopyFiles(source, target, files);
                    }
                    catch (Exception ex)
                    {
                        log.Warning(ex, "Character folder: import into {Target} failed.", target.Key);
                        failed.Add(target.Name);
                    }
                }

                var done = targets.Count - failed.Count;
                SetResult(failed.Count == 0
                    ? (done == 1 ? $"Imported into {targets[0].Name}." : $"Imported into {done} characters.")
                    : $"Imported into {done}, failed for {string.Join(", ", failed)}. See /xllog.", failed.Count > 0);
            }
            finally
            {
                detailsCache = null;
                Busy         = false;
            }
        });
    }

    private void CopyFiles(CharacterFolder source, CharacterFolder target, string[] files)
    {
        if (!Directory.Exists(target.Path))
            throw new DirectoryNotFoundException($"{target.FolderName} does not exist.");

        var charBackups = Path.Combine(backupRoot, target.FolderName);
        var backupDir   = Path.Combine(charBackups, DateTime.Now.ToString("yyyyMMdd-HHmmss"));
        foreach (var file in files)
        {
            var dst = Path.Combine(target.Path, file);
            if (!File.Exists(dst)) continue;
            Directory.CreateDirectory(backupDir);
            File.Copy(dst, Path.Combine(backupDir, file), true);
        }

        foreach (var file in files)
        {
            var src = Path.Combine(source.Path, file);
            if (File.Exists(src)) File.Copy(src, Path.Combine(target.Path, file), true);
        }

        if (Directory.Exists(charBackups))
        {
            foreach (var old in Directory.GetDirectories(charBackups).OrderByDescending(d => d).Skip(MaxBackups))
                Directory.Delete(old, true);
        }

        log.Information("Character folder: imported {Files} from {Source} into {Target}.",
            string.Join(", ", files), source.Key, target.Key);
    }

    private void OnLogout(int type, int code)
    {
        current   = null;
        storedKey = null;
    }

    private unsafe void OnFrameworkUpdate(IFramework fw)
    {
        if (!poll.Due()) return;

        if (gameUserPath == null)
        {
            var gf = GameFramework.Instance();
            var up = gf != null ? gf->UserPathString : null;
            // The game hands this back with forward slashes mixed in, which explorer.exe can't open.
            // GetFullPath turns them all into backslashes.
            if (!string.IsNullOrEmpty(up))
            {
                gameUserPath = Path.GetFullPath(up).TrimEnd(Path.DirectorySeparatorChar);
                current      = null;
            }
        }

        if (!Player.TryGetLocal(objectTable, out var player)) return;
        var cid = PlayerState.Instance()->ContentId;
        if (cid == 0) return;

        var world = Player.WorldName(player);
        if (string.IsNullOrEmpty(world)) return;
        var key = Player.CharacterKey(player);
        if (current?.Key != key || current.ContentId != cid)
            current = Folder(key, player.Name.TextValue, world, cid);

        // Remembered once per login, or as soon as the database gets switched on
        if (config.CharactersDbEnabled && storedKey != key)
        {
            characterDb.SetContentIds([(key, cid)]);
            storedKey = key;
        }
    }

    public void Dispose()
    {
        framework.Update   -= OnFrameworkUpdate;
        clientState.Logout -= OnLogout;
        chatGui.RemoveChatLinkHandler(OpenFolderLinkId);
    }
}
