using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Numerics;
using System.Reflection;
using System.Security.Cryptography;
using System.Text;
using Dalamud.Bindings.ImGui;
using Dalamud.Interface.Utility;
using Dalamud.Plugin;
using FFXIVClientStructs.FFXIV.Component.GUI;
using InteropGenerator.Runtime;

namespace HoliestFluffiness.Windows;

// /hdebug Debug tab: our own health check. Sigs are rescanned live against the running game, hooks
// and faults come from HookRegistry/FeatureFaults, ClientStructs is read straight off its resolver,
// and the exe hash matches SigTracker's so a build can be looked up there. Nothing here calls out
// to the network or invokes another plugin; the IPC check only asks whether a gate is registered.
public sealed partial class ProcessMonitorWindow
{
    private sealed record SigResult(string Name, string Pattern, nint Address, long Rva);
    private sealed record CsResult(string Name, string Sig, nint Value, bool Used);
    private sealed record IpcResult(string Name, bool Registered);

    // A feature is healthy when its hooks exist, its sigs are found, the ClientStructs functions it
    // calls resolved, and nothing reported a fault against it. Config: null = always on.
    // Owners: HookRegistry owner names (the file that made the hook). Sigs: field names in Sigs.cs.
    // Cs: ClientStructs functions called outside a hook, by resolver name minus "FFXIVClientStructs.FFXIV.".
    private sealed record FeatureDef(string Name, Func<Configuration, bool>? Config, string[] Owners,
        string[] Faults, string[] Sigs, string[] Cs);

    private const string CsSetValue = "Component.GUI.StringArrayData.SetValue";

    private static readonly FeatureDef[] Features =
    [
        new("Action fade",          c => c.ActionFadeEnabled,                     ["ActionFadeHandler"],       [], [], []),
        new("Apartment sweep walk", null,                                         ["PointWalker"],             ["PointWalker"],
            ["RMIWalk", "RMIWalkIsInputEnabled1", "RMIWalkIsInputEnabled2"], []),
        new("Combat hit sounds",    c => c.CombatCEnabled || c.CombatChoEnabled || c.CombatChtEnabled ||
                                         c.CombatDEnabled || c.CombatDcEnabled,   ["CombatHitHandler"],        ["CombatHitPreview"], [], []),
        new("Draw/sheathe emote",   c => c.DrawSheatheEmoteEnabled,               ["DrawSheatheHandler"],      [], [], []),
        // Dalamud's nameplate FreeCompanyTag setter goes through StringArrayData.SetValue
        new("Dynamic traveler",     c => c.DynamicTravelerEnabled,                [],                          ["DynamicTraveler"], [], [CsSetValue]),
        new("Fast mouse click fix", c => c.FastMouseClickFixEnabled,              [],                          ["FastMouseClickFix"], ["MouseClickDelay"], []),
        new("Food check countdown", null,                                         ["FoodCheckHandler"],        [], ["CountdownTimer"], []),
        new("Login tweaks",         c => c.LoginSkipLogo || c.PreloadTerritory,   ["LoginEnhancementHandler"], [], [], []),
        new("No kill",              c => c.NoKillEnabled,                         ["NoKillHandler"],           [], ["LobbyError"], []),
        new("Physics",              c => c.PhysicsEnabled,                        ["PhysicsHandler"],          [], [], []),
        new("Ready check",          null,                                         ["ReadyCheckHandler", "Plugin"], [], [], []),
        new("Repair indicator",     c => c.RepairLowEnabled || c.RepairCriticalEnabled, ["RepairHandler"],     ["Repair"],
            ["LoadIconByID", "ReceiveEvent"], []),
        new("Skip zone fade",       c => c.SkipFadeEnabled,                       ["RenderingHandler"],        [], ["FadeMiddleBackDraw"], []),
        new("Teleport cast bar",    c => c.CastBarAetheryteEnabled,               ["CastBarHandler"],          ["CastBar"], [], [CsSetValue]),
        new("Ward info",            c => c.WardInfoWindowEnabled,                 ["WardInfoHandler"],         [], [], []),
    ];

    private const string LifestreamName = "Lifestream";
    private static readonly string[] LifestreamIpc =
    [
        "Lifestream.IsBusy", "Lifestream.Abort", "Lifestream.ChangeCharacter", "Lifestream.GoToHousingAddress",
        "Lifestream.HousingAethernetTeleportById", "Lifestream.GetActiveResidentialAetheryte",
    ];

    private List<SigResult>? sigResults;
    private List<CsResult>?  csResults;
    private int              csTotal;
    private string?          csError;
    private List<IpcResult>? ipcResults;
    private string           lifestreamState = "";
    private DateTime         refreshedAt;
    private string?          envGameVer;
    private string?          envExeHash;

    // ---------------------------------------------------------------- data

    private void RefreshDebug()
    {
        ScanSigs();
        CheckClientStructs();
        CheckDependencies();
        refreshedAt = DateTime.Now;
    }

    private void ScanSigs()
    {
        var baseAddr = sigScanner.Module.BaseAddress;
        sigResults = typeof(Sigs)
            .GetFields(BindingFlags.Public | BindingFlags.Static)
            .Where(f => f is { IsLiteral: true } && f.FieldType == typeof(string))
            .Select(f =>
            {
                var pattern = (string)f.GetRawConstantValue()!;
                var found   = sigScanner.TryScanText(pattern, out var addr);
                return new SigResult(f.Name, pattern, found ? addr : 0, found ? addr - baseAddr : -1);
            })
            .OrderBy(r => r.Name, StringComparer.Ordinal)
            .ToList();
    }

    // ClientStructs leaves an unresolved address at 0 rather than throwing, so a broken sig only shows
    // up when something calls it. The resolver keeps every registered address, so read them all here.
    private void CheckClientStructs()
    {
        try
        {
            var used = ClientStructsUsedByUs();
            var all  = Resolver.GetInstance.Addresses.ToArray();
            csTotal   = all.Length;
            csResults = all
                .Select(a => new CsResult(a.Name, a.String.Trim(), a.Value, used.Contains(a.Name)))
                .Where(r => r.Used || r.Value == 0)
                .OrderBy(r => r.Value != 0).ThenBy(r => !r.Used).ThenBy(r => r.Name, StringComparer.Ordinal)
                .ToList();
            csError = null;
        }
        catch (Exception ex)
        {
            csResults = null;
            csError   = ex.Message;
        }
    }

    // Every ClientStructs member our own assembly references, as resolver address names
    // ("Namespace.Struct.Method"). Calls and MemberFunctionPointers getters both land on the same name.
    private static HashSet<string> ClientStructsUsedByUs()
    {
        var names  = new HashSet<string>(StringComparer.Ordinal);
        var module = typeof(ProcessMonitorWindow).Module;
        const int memberRefTable = 0x0A000000;

        // Past the end of the table the runtime throws ArgumentOutOfRange; the run-of-failures cap is a
        // backstop in case it ever throws something else there, so this can never spin forever.
        for (int row = 1, misses = 0; row < 0xFFFFFF && misses < 256; row++)
        {
            MemberInfo? m;
            try { m = module.ResolveMember(memberRefTable | row); misses = 0; }
            catch (ArgumentOutOfRangeException) { break; }
            catch (Exception) { misses++; continue; } // generic context, unresolvable refs: not ours to report

            var type = m?.DeclaringType;
            if (type?.FullName is not { } full || !full.StartsWith("FFXIVClientStructs.", StringComparison.Ordinal)) continue;

            var name = m!.Name;
            if (name.StartsWith("get_", StringComparison.Ordinal)) name = name[4..];
            foreach (var nested in (string[])["+MemberFunctionPointers", "+StaticAddressPointers", "+Addresses"])
            {
                if (!full.EndsWith(nested, StringComparison.Ordinal)) continue;
                full = full[..^nested.Length];
                if (nested == "+StaticAddressPointers" && name.StartsWith('p')) name = name[1..];
                break;
            }
            names.Add($"{full}.{name}");
        }
        return names;
    }

    private void CheckDependencies()
    {
        var ls = pluginInterface.InstalledPlugins.FirstOrDefault(p => p.InternalName == LifestreamName);
        lifestreamState = ls == null ? "not installed" : ls.IsLoaded ? $"loaded  v{ls.Version}" : $"installed but not loaded  v{ls.Version}";

        ipcResults = LifestreamIpc.Select(name =>
        {
            try
            {
                var gate = pluginInterface.GetIpcSubscriber<object>(name);
                return new IpcResult(name, gate.HasFunction || gate.HasAction);
            }
            catch (Exception) { return new IpcResult(name, false); }
        }).ToList();
    }

    // Same identity SigTracker records as exe_hash: MD5 of the exe's first 4 KB, first 8 hex chars
    private void ReadEnvironment()
    {
        envGameVer = envExeHash = "unknown";
        try
        {
            var exe = Process.GetCurrentProcess().MainModule?.FileName;
            if (exe == null) return;

            var verFile = Path.Combine(Path.GetDirectoryName(exe)!, "ffxivgame.ver");
            if (File.Exists(verFile)) envGameVer = File.ReadAllText(verFile).Trim();

            var head = new byte[4096];
            using (var fs = File.OpenRead(exe))
                fs.ReadExactly(head, 0, (int)Math.Min(head.Length, fs.Length));
            envExeHash = Convert.ToHexStringLower(MD5.HashData(head))[..8];
        }
        catch (Exception ex) { envExeHash = $"error: {ex.Message}"; }
    }

    // "1.2.3+<40 hex>" reads better with the commit cut to 8, which is also what GitHub links take
    private static string VersionOf(Assembly asm)
    {
        var v = asm.GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion
                ?? asm.GetName().Version?.ToString() ?? "?";
        var plus = v.IndexOf('+');
        return plus >= 0 && v.Length - plus > 9 ? v[..(plus + 9)] : v;
    }

    private enum Health { Off, Ok, Degraded, Broken }

    private Health FeatureHealth(FeatureDef f, List<HookRegistry.Entry> hooks, List<FeatureFaults.Entry> faults,
        out string detail)
    {
        var myHooks     = hooks.Where(h => f.Owners.Contains(h.Owner)).ToList();
        var failedHooks = myHooks.Where(h => h.Hook == null).ToList();
        var myFaults    = faults.Where(x => f.Faults.Contains(x.Key)).ToList();
        var missingSigs = sigResults?.Where(r => r.Address == 0 && f.Sigs.Contains(r.Name)).Select(r => r.Name).ToList() ?? [];
        var brokenCs    = csResults?.Where(r => r.Value == 0 && f.Cs.Contains(ShortCsName(r.Name))).Select(r => ShortCsName(r.Name)).ToList() ?? [];

        var problems = failedHooks.Select(h => $"hook {h.Name} failed: {h.Error}")
            .Concat(missingSigs.Select(n => $"sig {n} not found"))
            .Concat(brokenCs.Select(n => $"{ShortFn(n)} unresolved in ClientStructs"))
            .Concat(myFaults.Select(x => $"{(x.Disabled ? "disabled" : "fault")} x{x.Count}: {x.Reason}"))
            .ToList();

        if (problems.Count > 0)
        {
            detail = string.Join("\n", problems);
            return failedHooks.Count > 0 || missingSigs.Count > 0 || brokenCs.Count > 0 || myFaults.Any(x => x.Disabled)
                ? Health.Broken : Health.Degraded;
        }

        // Healthy: say what it rests on, so a glance shows which feature a hook or sig belongs to
        var parts = new List<string>();
        if (myHooks.Count > 0) parts.Add("hooks " + string.Join(", ", myHooks.Select(h => h.Name)));
        if (f.Sigs.Length > 0) parts.Add("sigs " + string.Join(", ", f.Sigs));
        if (f.Cs.Length > 0)   parts.Add("calls " + string.Join(", ", f.Cs.Select(ShortFn)));
        detail = parts.Count > 0 ? string.Join("   ", parts) : "no native dependencies";
        return f.Config == null || f.Config(config) ? Health.Ok : Health.Off;
    }

    // "Component.GUI.StringArrayData.SetValue" -> "StringArrayData.SetValue"
    private static string ShortFn(string name)
    {
        var last = name.LastIndexOf('.');
        var prev = last > 0 ? name.LastIndexOf('.', last - 1) : -1;
        return prev >= 0 ? name[(prev + 1)..] : name;
    }

    private static (string Text, Vector4 Col) HealthText(Health h) => h switch
    {
        Health.Broken   => ("BROKEN",   Theme.ColRed),
        Health.Degraded => ("degraded", Theme.ColWarning),
        Health.Ok       => ("ok",       Theme.ColGreen),
        _               => ("off",      Theme.ColWhiteDim),
    };

    // ---------------------------------------------------------------- drawing

    private void DrawDebug()
    {
        if (envExeHash == null) ReadEnvironment();
        if (sigResults == null) RefreshDebug();

        var hooks  = HookRegistry.Snapshot();
        var faults = FeatureFaults.Snapshot();

        if (ImGui.Button("Refresh")) RefreshDebug();
        if (ImGui.IsItemHovered()) ImGui.SetTooltip("Rescans sigs, rereads ClientStructs and checks Lifestream.");
        ImGui.SameLine();
        if (ImGui.Button("Copy debug info"))
        {
            ImGui.SetClipboardText(BuildDebugReport(hooks, faults));
            Common.ShowToast("hdebug", "Debug info copied to clipboard", 3f);
        }
        ImGui.SameLine();
        Common.DimmedText($"last refresh {refreshedAt:HH:mm:ss}");

        ImGui.Spacing();
        DebugRow("Plugin",        VersionOf(Assembly.GetExecutingAssembly()));
        DebugRow("Dalamud",       VersionOf(typeof(IDalamudPluginInterface).Assembly));
        DebugRow("ClientStructs", VersionOf(typeof(StringArrayData).Assembly));
        DebugRow("Game",          envGameVer!);
        DebugRow("Exe hash",      $"{envExeHash}   (SigTracker exe_hash)");
        ImGui.Spacing();

        // Features
        var states  = Features.Select(f => (Def: f, Health: FeatureHealth(f, hooks, faults, out var d), Detail: d)).ToList();
        var bad     = states.Count(s => s.Health is Health.Broken or Health.Degraded);
        if (Header($"Features: {(bad == 0 ? "all healthy" : $"{bad} need attention")}###dbgFeatures", bad > 0, true))
            DrawFeatureTable(states);

        // Faults
        if (Header($"Faults: {(faults.Count == 0 ? "none" : $"{faults.Count} reported")}###dbgFaults", faults.Count > 0, faults.Count > 0))
            DrawFaultTable(faults);

        // Signatures
        var missing = sigResults!.Count(s => s.Address == 0);
        if (Header($"Signatures: {(missing == 0 ? $"all {sigResults!.Count} found" : $"{missing} of {sigResults!.Count} missing")}###dbgSigs", missing > 0, missing > 0))
            DrawSigTable();

        // Hooks
        var failed = hooks.Count(h => h.Hook == null);
        if (Header($"Hooks: {(failed == 0 ? $"all {hooks.Count} created" : $"{failed} of {hooks.Count} failed")}###dbgHooks", failed > 0, failed > 0))
            DrawHookTable(hooks);

        // ClientStructs
        var csUsedBroken = csResults?.Count(r => r.Used && r.Value == 0) ?? 0;
        var csBroken     = csResults?.Count(r => r.Value == 0) ?? 0;
        var csLabel = csError != null ? "unavailable"
            : csBroken == 0 ? $"all {csTotal} resolved"
            : $"{csBroken} of {csTotal} unresolved, {csUsedBroken} used by us";
        if (Header($"ClientStructs: {csLabel}###dbgCs", csUsedBroken > 0 || csError != null, csUsedBroken > 0))
            DrawClientStructsTable();

        // Dependencies
        var ipcMissing = ipcResults?.Count(r => !r.Registered) ?? 0;
        if (Header($"Lifestream: {lifestreamState}{(ipcMissing > 0 ? $", {ipcMissing} IPC missing" : "")}###dbgDeps", ipcMissing > 0, false))
            DrawIpcTable();
    }

    // Collapsing header whose label turns red when its section has a problem
    private static bool Header(string label, bool problem, bool defaultOpen)
    {
        if (problem) ImGui.PushStyleColor(ImGuiCol.Text, Theme.ColRed);
        else         ImGui.PushStyleColor(ImGuiCol.Text, Theme.ColGold);
        var open = ImGui.CollapsingHeader(label, defaultOpen ? ImGuiTreeNodeFlags.DefaultOpen : ImGuiTreeNodeFlags.None);
        ImGui.PopStyleColor();
        return open;
    }

    private static void DebugRow(string label, string value)
    {
        Common.DimmedText(label);
        ImGui.SameLine(110f * ImGuiHelpers.GlobalScale);
        ImGui.TextUnformatted(value);
    }

    private const ImGuiTableFlags DebugTableFlags =
        ImGuiTableFlags.RowBg | ImGuiTableFlags.BordersInnerV | ImGuiTableFlags.SizingStretchProp | ImGuiTableFlags.Resizable;

    private static void Cell(string text) { ImGui.TableNextColumn(); ImGui.TextUnformatted(text); }
    private static void DimCell(string text) { ImGui.TableNextColumn(); Common.DimmedText(text); }
    private static void ColCell(string text, Vector4 col, string? tip = null)
    {
        ImGui.TableNextColumn();
        ImGui.TextColored(col, text);
        if (!string.IsNullOrEmpty(tip) && ImGui.IsItemHovered()) ImGui.SetTooltip(tip);
    }

    private static void DrawFeatureTable(List<(FeatureDef Def, Health Health, string Detail)> states)
    {
        if (!ImGui.BeginTable("##hdbgFeatures", 4, DebugTableFlags)) return;
        ImGui.TableSetupColumn("Feature", ImGuiTableColumnFlags.WidthStretch, 1.4f);
        ImGui.TableSetupColumn("Setting", ImGuiTableColumnFlags.WidthStretch, 0.6f);
        ImGui.TableSetupColumn("Health",  ImGuiTableColumnFlags.WidthStretch, 0.6f);
        ImGui.TableSetupColumn("Detail",  ImGuiTableColumnFlags.WidthStretch, 2.6f);
        Common.TableHeadersRow();

        foreach (var (def, health, detail) in states.OrderBy(s => s.Health is Health.Ok or Health.Off).ThenBy(s => s.Def.Name))
        {
            ImGui.TableNextRow();
            Cell(def.Name);
            DimCell(def.Config == null ? "always" : health == Health.Off ? "off" : "on");
            var (text, col) = HealthText(health);
            var problem = health is Health.Broken or Health.Degraded;
            ColCell(text, col, problem ? detail : null);
            var first = detail.Split('\n')[0];
            if (problem) ColCell(first, col, detail);
            else         DimCell(first);
        }
        ImGui.EndTable();
    }

    private static void DrawFaultTable(List<FeatureFaults.Entry> faults)
    {
        if (faults.Count == 0) { Common.DimmedText("Nothing has failed since the plugin loaded."); return; }
        if (!ImGui.BeginTable("##hdbgFaults", 5, DebugTableFlags)) return;
        ImGui.TableSetupColumn("Feature", ImGuiTableColumnFlags.WidthStretch, 1.0f);
        ImGui.TableSetupColumn("State",   ImGuiTableColumnFlags.WidthStretch, 1.1f);
        ImGui.TableSetupColumn("Count",   ImGuiTableColumnFlags.WidthStretch, 0.4f);
        ImGui.TableSetupColumn("Last",    ImGuiTableColumnFlags.WidthStretch, 0.6f);
        ImGui.TableSetupColumn("Reason",  ImGuiTableColumnFlags.WidthStretch, 3.0f);
        Common.TableHeadersRow();

        foreach (var f in faults.OrderBy(f => f.Key, StringComparer.Ordinal))
        {
            ImGui.TableNextRow();
            Cell(f.Key);
            if (f.Disabled) ColCell("disabled until reload", Theme.ColRed);
            else            ColCell("failing", Theme.ColWarning);
            Cell(f.Count.ToString());
            DimCell($"{f.Last:HH:mm:ss}");
            ImGui.TableNextColumn();
            Common.DimmedText(f.Reason);
            if (ImGui.IsItemHovered()) ImGui.SetTooltip($"{f.Reason}\nfirst {f.First:HH:mm:ss}");
        }
        ImGui.EndTable();
    }

    private void DrawSigTable()
    {
        if (!ImGui.BeginTable("##hdbgSigs", 4, DebugTableFlags)) return;
        ImGui.TableSetupColumn("Name",    ImGuiTableColumnFlags.WidthStretch, 1.6f);
        ImGui.TableSetupColumn("Status",  ImGuiTableColumnFlags.WidthStretch, 0.7f);
        ImGui.TableSetupColumn("RVA",     ImGuiTableColumnFlags.WidthStretch, 0.9f);
        ImGui.TableSetupColumn("Pattern", ImGuiTableColumnFlags.WidthStretch, 3.0f);
        Common.TableHeadersRow();

        foreach (var s in sigResults!)
        {
            ImGui.TableNextRow();
            Cell(s.Name);
            if (s.Address != 0) ColCell("found", Theme.ColGreen);
            else                ColCell("MISSING", Theme.ColRed);
            ImGui.TableNextColumn();
            if (s.Address != 0)
            {
                ImGui.TextUnformatted($"0x{s.Rva:x}");
                if (ImGui.IsItemHovered()) ImGui.SetTooltip($"Absolute 0x{s.Address:X}. Call sigs (E8) resolve to the call target.");
            }
            else Common.DimmedText("-");
            DimCell(s.Pattern);
        }
        ImGui.EndTable();
    }

    private static void DrawHookTable(List<HookRegistry.Entry> hooks)
    {
        Common.DimmedText("idle = created, waiting for its feature to be turned on");
        if (!ImGui.BeginTable("##hdbgHooks", 4, DebugTableFlags)) return;
        ImGui.TableSetupColumn("Owner",   ImGuiTableColumnFlags.WidthStretch, 1.4f);
        ImGui.TableSetupColumn("Hook",    ImGuiTableColumnFlags.WidthStretch, 1.6f);
        ImGui.TableSetupColumn("Status",  ImGuiTableColumnFlags.WidthStretch, 0.7f);
        ImGui.TableSetupColumn("Address", ImGuiTableColumnFlags.WidthStretch, 1.2f);
        Common.TableHeadersRow();

        foreach (var h in hooks.OrderBy(h => h.Owner, StringComparer.Ordinal).ThenBy(h => h.Name, StringComparer.Ordinal))
        {
            ImGui.TableNextRow();
            Cell(h.Owner);
            Cell(h.Name);
            var (text, col) = HookStatus(h);
            ColCell(text, col, h.Error);
            if (h.Hook != null) Cell($"0x{h.Hook.Address:X}");
            else                DimCell("-");
        }
        ImGui.EndTable();
    }

    private static (string Text, Vector4 Col) HookStatus(HookRegistry.Entry h) => h.Hook switch
    {
        null                  => ("FAILED",   Theme.ColRed),
        { IsDisposed: true }  => ("disposed", Theme.ColWarning),
        { IsEnabled: true }   => ("enabled",  Theme.ColGreen),
        _                     => ("idle",     Theme.ColWhiteDim),
    };

    private static string ShortCsName(string name) =>
        name.StartsWith("FFXIVClientStructs.FFXIV.", StringComparison.Ordinal) ? name["FFXIVClientStructs.FFXIV.".Length..] : name;

    private void DrawClientStructsTable()
    {
        if (csError != null) { ImGui.TextColored(Theme.ColRed, $"Could not read the resolver: {csError}"); return; }
        Common.DimmedText("Functions we use, plus anything unresolved. Unresolved + used = a feature of ours that will fail.");
        if (!ImGui.BeginTable("##hdbgCs", 4, DebugTableFlags | ImGuiTableFlags.ScrollY,
                new Vector2(0, Math.Min(csResults!.Count + 1, 16) * (ImGui.GetTextLineHeight() + ImGui.GetStyle().CellPadding.Y * 2) + 4f)))
            return;
        ImGui.TableSetupScrollFreeze(0, 1);
        ImGui.TableSetupColumn("Function", ImGuiTableColumnFlags.WidthStretch, 2.4f);
        ImGui.TableSetupColumn("Used",     ImGuiTableColumnFlags.WidthStretch, 0.4f);
        ImGui.TableSetupColumn("Status",   ImGuiTableColumnFlags.WidthStretch, 0.7f);
        ImGui.TableSetupColumn("Sig",      ImGuiTableColumnFlags.WidthStretch, 2.4f);
        Common.TableHeadersRow();

        foreach (var r in csResults!)
        {
            ImGui.TableNextRow();
            Cell(ShortCsName(r.Name));
            if (r.Used) Cell("yes"); else DimCell("-");
            if (r.Value != 0)  ColCell("resolved",   Theme.ColGreen, $"0x{r.Value:X}");
            else if (r.Used)   ColCell("UNRESOLVED", Theme.ColRed);
            else               ColCell("unresolved", Theme.ColWarning);
            DimCell(r.Sig);
        }
        ImGui.EndTable();
    }

    private void DrawIpcTable()
    {
        Common.DimmedText("Apartment sweep, ward info teleports and character switching use these. Only checks the gate is registered.");
        if (!ImGui.BeginTable("##hdbgIpc", 2, DebugTableFlags)) return;
        ImGui.TableSetupColumn("IPC",    ImGuiTableColumnFlags.WidthStretch, 2.0f);
        ImGui.TableSetupColumn("Status", ImGuiTableColumnFlags.WidthStretch, 0.7f);
        Common.TableHeadersRow();
        foreach (var r in ipcResults!)
        {
            ImGui.TableNextRow();
            Cell(r.Name);
            if (r.Registered) ColCell("registered", Theme.ColGreen);
            else              ColCell("missing",    Theme.ColRed);
        }
        ImGui.EndTable();
    }

    // ---------------------------------------------------------------- report

    private string BuildDebugReport(List<HookRegistry.Entry> hooks, List<FeatureFaults.Entry> faults)
    {
        var sb = new StringBuilder();
        sb.AppendLine("```");
        sb.AppendLine($"HF debug  {DateTime.Now:yyyy-MM-dd HH:mm}");
        sb.AppendLine($"Plugin         {VersionOf(Assembly.GetExecutingAssembly())}");
        sb.AppendLine($"Dalamud        {VersionOf(typeof(IDalamudPluginInterface).Assembly)}");
        sb.AppendLine($"ClientStructs  {VersionOf(typeof(StringArrayData).Assembly)}");
        sb.AppendLine($"Game           {envGameVer}   exe {envExeHash}");
        sb.AppendLine($"Lifestream     {lifestreamState}");

        sb.AppendLine();
        sb.AppendLine("Features");
        foreach (var f in Features)
        {
            var h = FeatureHealth(f, hooks, faults, out var detail);
            sb.AppendLine($"  {f.Name,-22} {HealthText(h).Text,-9} {detail.Replace('\n', ';')}");
        }

        if (faults.Count > 0)
        {
            sb.AppendLine();
            sb.AppendLine("Faults");
            foreach (var f in faults.OrderBy(f => f.Key, StringComparer.Ordinal))
                sb.AppendLine($"  {f.Key,-22} {(f.Disabled ? "disabled" : "failing"),-9} x{f.Count}  {f.Reason}");
        }

        sb.AppendLine();
        sb.AppendLine("Signatures");
        foreach (var s in sigResults!)
            sb.AppendLine($"  {s.Name,-24} {(s.Address != 0 ? $"0x{s.Rva:x}" : "MISSING")}");

        sb.AppendLine();
        sb.AppendLine("Hooks");
        foreach (var h in hooks.OrderBy(h => h.Owner, StringComparer.Ordinal).ThenBy(h => h.Name, StringComparer.Ordinal))
            sb.AppendLine($"  {h.Owner,-24} {h.Name,-24} {HookStatus(h).Text}{(h.Error != null ? $"  ({h.Error})" : "")}");

        sb.AppendLine();
        if (csResults != null)
        {
            var unresolved = csResults.Where(r => r.Value == 0).ToList();
            sb.AppendLine($"ClientStructs  {csTotal - unresolved.Count}/{csTotal} resolved");
            foreach (var r in unresolved)
                sb.AppendLine($"  {(r.Used ? "USED " : "     ")}{ShortCsName(r.Name)}");
        }
        else sb.AppendLine($"ClientStructs  unavailable ({csError})");

        if (ipcResults != null && ipcResults.Any(r => !r.Registered))
            sb.AppendLine($"IPC missing    {string.Join(", ", ipcResults.Where(r => !r.Registered).Select(r => r.Name))}");
        sb.AppendLine("```");
        return sb.ToString();
    }
}
