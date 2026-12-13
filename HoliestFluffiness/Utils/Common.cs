using System;
using System.Collections.Generic;
using System.Diagnostics.CodeAnalysis;
using System.Linq;
using System.Numerics;
using System.Runtime.CompilerServices;
using System.Threading;
using System.Threading.Tasks;
using Dalamud.Bindings.ImGui;
using Dalamud.Game.ClientState.Conditions;
using Dalamud.Hooking;
using Dalamud.Game.ClientState.Objects.SubKinds;
using Dalamud.Game.ClientState.Objects.Types;
using Dalamud.Interface.Utility;
using Dalamud.Plugin;
using Dalamud.Plugin.Services;
using FFXIVClientStructs.FFXIV.Client.System.String;
using FFXIVClientStructs.FFXIV.Client.UI;
using FFXIVClientStructs.FFXIV.Component.GUI;

namespace HoliestFluffiness;

internal static class Common
{
    // TextUnformatted, so player and FC names are never read as format strings
    internal static void ColoredText(Vector4 color, string text)
    {
        ImGui.PushStyleColor(ImGuiCol.Text, color);
        ImGui.TextUnformatted(text);
        ImGui.PopStyleColor();
    }

    internal static void DimmedText(string text) => ColoredText(Theme.ColWhiteDim, text);

    internal static void DimmedTextWrapped(string text)
    {
        ImGui.PushStyleColor(ImGuiCol.Text, Theme.ColWhiteDim);
        ImGui.TextWrapped(text);
        ImGui.PopStyleColor();
    }

    internal static bool IsPluginLoaded(IDalamudPluginInterface pluginInterface, string name) =>
        pluginInterface.InstalledPlugins.Any(p => p.InternalName == name && p.IsLoaded);

    // Base classes included; anything unlisted (crafters, gatherers) falls through to "other"
    private static readonly HashSet<string> TankJobs =
        new(StringComparer.OrdinalIgnoreCase) { "PLD", "WAR", "DRK", "GNB", "GLA", "MRD" };
    private static readonly HashSet<string> HealerJobs =
        new(StringComparer.OrdinalIgnoreCase) { "WHM", "SCH", "AST", "SGE", "CNJ" };
    private static readonly HashSet<string> DpsJobs =
        new(StringComparer.OrdinalIgnoreCase)
        {
            "MNK", "DRG", "NIN", "SAM", "RPR", "VPR", "PGL", "LNC", "ROG",  // melee
            "BRD", "MCH", "DNC", "ARC",                                     // physical ranged
            "BLM", "SMN", "RDM", "PCT", "BLU", "THM", "ACN",                // casters
        };

    internal static Vector4 JobRoleColor(string jobAbbr) =>
          TankJobs.Contains(jobAbbr)   ? Theme.ColRoleTank
        : HealerJobs.Contains(jobAbbr) ? Theme.ColRoleHealer
        : DpsJobs.Contains(jobAbbr)    ? Theme.ColRoleDps
        : Theme.ColRoleOther;

    private static readonly string[] ShortenNumberSuffixes = ["", "K", "M", "B", "T"];

    // 100000 -> "100K", 1200000 -> "1.2M"; a trailing ".0" is dropped
    internal static string ShortenNumber(long num)
    {
        var sign = num < 0 ? "-" : "";
        double value = Math.Abs(num);
        var    tier  = 0;

        while (value >= 1000 && tier < ShortenNumberSuffixes.Length - 1)
        {
            value /= 1000;
            tier++;
        }

        if (tier == 0) return num.ToString("N0");

        value = Math.Round(value, 1, MidpointRounding.AwayFromZero);
        if (value >= 1000 && tier < ShortenNumberSuffixes.Length - 1)
        {
            value = Math.Round(value / 1000, 1, MidpointRounding.AwayFromZero);
            tier++;
        }

        var formatted = value % 1 == 0 ? $"{(long)value}" : $"{value:0.0}";
        return $"{sign}{formatted}{ShortenNumberSuffixes[tier]}";
    }

    // Non-positive slots are ping timeouts or unfilled entries, and are skipped
    internal static (int Samples, int Avg, int Min, int Max) ComputeSampleStats(float[] data)
    {
        var samples = 0;
        var sum     = 0f;
        var min     = float.MaxValue;
        var max     = float.MinValue;

        foreach (var v in data)
        {
            if (v <= 0) continue;
            samples++;
            sum += v;
            if (v < min) min = v;
            if (v > max) max = v;
        }

        return samples > 0
            ? (samples, (int)(sum / samples), (int)min, (int)max)
            : (0, 0, 0, 0);
    }

    // Null while the world sheet row is unresolvable, which happens briefly during zone/login
    // Cached per world: nearby scans call this per player and world names never change
    private static readonly System.Collections.Concurrent.ConcurrentDictionary<uint, string> worldNames = new();

    internal static string? WorldName(IPlayerCharacter player)
    {
        var id = player.HomeWorld.RowId;
        if (worldNames.TryGetValue(id, out var cached)) return cached;
        var name = player.HomeWorld.ValueNullable?.Name.ExtractText();
        if (!string.IsNullOrEmpty(name)) worldNames[id] = name;
        return name;
    }

    // Canonical "Name@World" identity used as the key for every per-character store.
    internal static string CharacterKey(IPlayerCharacter player) =>
        $"{player.Name.TextValue}@{WorldName(player)}";

    internal static string? GetCurrentPlayerKey(IObjectTable objectTable) =>
        TryGetLocalPlayer(objectTable, out var player) ? CharacterKey(player) : null;

    // OnlineStatus row for the AFK marker, set by /afk or by idling
    internal const uint AfkOnlineStatus = 17;

    internal static bool IsAfk(IPlayerCharacter player) => player.OnlineStatus.RowId == AfkOnlineStatus;

    // Local player is always slot 0; false means not logged in or mid-transition
    internal static bool TryGetLocalPlayer(IObjectTable objectTable, [NotNullWhen(true)] out IPlayerCharacter? player)
    {
        player = objectTable[0] as IPlayerCharacter;
        return player != null;
    }

    // ── Conditions ────────────────────────────────────────────────────────────

    // Loading screen or zone transition
    internal static bool IsBetweenAreas(ICondition condition) =>
        condition[ConditionFlag.BetweenAreas] || condition[ConditionFlag.BetweenAreas51];

    // Inside any instanced duty
    internal static bool IsBoundByDuty(ICondition condition) =>
        condition[ConditionFlag.BoundByDuty] || condition[ConditionFlag.BoundByDuty56] || condition[ConditionFlag.BoundByDuty95];

    // ── Cancellation ──────────────────────────────────────────────────────────

    internal static void CancelAndDispose(ref CancellationTokenSource? cts)
    {
        cts?.Cancel();
        cts?.Dispose();
        cts = null;
    }

    // Runs action on the framework thread after delayMs; a new call with the same slot cancels the
    // pending one. Token is captured up front since .Token throws on a disposed source.
    internal static void RunAfter(IFramework framework, ref CancellationTokenSource? slot, int delayMs, Action action)
    {
        CancelAndDispose(ref slot);
        var cts = new CancellationTokenSource();
        slot = cts;
        var token = cts.Token;
        Task.Run(async () =>
        {
            try { await Task.Delay(delayMs, token); }
            catch (OperationCanceledException) { return; }
            await framework.RunOnFrameworkThread(action);
        });
    }

    // ── Native hook helpers ───────────────────────────────────────────────────

    // Null instead of throwing, so one moved signature disables one feature, not the plugin
    internal static Hook<T>? TryCreateHook<T>(nint address, T detour, IGameInteropProvider gameInterop,
        IPluginLog log, string failureMessage, bool enable = true,
        [CallerFilePath] string callerFile = "") where T : Delegate
    {
        try
        {
            // ClientStructs leaves an unresolved function pointer at 0 instead of throwing
            if (address == 0) throw new InvalidOperationException("ClientStructs did not resolve the address");
            var hook = gameInterop.HookFromAddress(address, detour);
            if (enable) hook.Enable();
            HookRegistry.Record(callerFile, HookRegistry.NameOf<T>(), hook);
            return hook;
        }
        catch (Exception ex)
        {
            log.Warning(ex, failureMessage);
            HookRegistry.Record(callerFile, HookRegistry.NameOf<T>(), null, ex);
            return null;
        }
    }

    // Same contract as TryCreateHook, for addresses coming from Sigs.cs rather than ClientStructs
    internal static Hook<T>? TryCreateHookFromSignature<T>(string signature, T detour, IGameInteropProvider gameInterop,
        IPluginLog log, string failureMessage, bool enable = true,
        [CallerFilePath] string callerFile = "") where T : Delegate
    {
        try
        {
            var hook = gameInterop.HookFromSignature(signature, detour);
            if (enable) hook.Enable();
            HookRegistry.Record(callerFile, HookRegistry.NameOf<T>(), hook);
            return hook;
        }
        catch (Exception ex)
        {
            log.Warning(ex, failureMessage);
            HookRegistry.Record(callerFile, HookRegistry.NameOf<T>(), null, ex);
            return null;
        }
    }

    // ── ImGui style helpers ───────────────────────────────────────────────────
    // Each Push*/Pop* pair always moves a fixed colour count, so callers can PopStyleColor(N) safely.
    // With the custom theme off the ambient Dalamud colour is pushed, a visual no-op.

    private static Vector4 Amb(ImGuiCol slot) => ImGui.GetStyle().Colors[(int)slot];

    private static Vector4 T(Vector4 custom, ImGuiCol slot) => Theme.UseCustom ? custom : Amb(slot);

    // The custom colour when the custom theme is on, else whatever Dalamud's style has in that slot
    internal static Vector4 Themed(Vector4 custom, ImGuiCol slot) => T(custom, slot);

    // T plus the opacity knob, so backgrounds fade with the window body instead of sitting on top
    private static Vector4 FadeT(Vector4 custom, ImGuiCol slot) => Theme.Fade(Theme.UseCustom ? custom : Amb(slot));

    internal static void PushWindowTheme()
    {
        ImGui.PushStyleColor(ImGuiCol.WindowBg,             FadeT(Theme.ColSecondary, ImGuiCol.WindowBg));
        ImGui.PushStyleColor(ImGuiCol.Text,                 T(Theme.ColWhite,     ImGuiCol.Text));
        ImGui.PushStyleColor(ImGuiCol.TitleBg,              T(Theme.ColHighlight, ImGuiCol.TitleBg));
        ImGui.PushStyleColor(ImGuiCol.TitleBgActive,        T(Theme.ColHighlight, ImGuiCol.TitleBgActive));
        ImGui.PushStyleColor(ImGuiCol.FrameBg,              T(Theme.ColPrimary,   ImGuiCol.FrameBg));
        ImGui.PushStyleColor(ImGuiCol.FrameBgHovered,       T(Theme.ColHighlight, ImGuiCol.FrameBgHovered));
        ImGui.PushStyleColor(ImGuiCol.ScrollbarBg,          FadeT(Theme.ColHighlight, ImGuiCol.ScrollbarBg));
        ImGui.PushStyleColor(ImGuiCol.ScrollbarGrab,        T(Theme.ColGoldSub,   ImGuiCol.ScrollbarGrab));
        ImGui.PushStyleColor(ImGuiCol.ScrollbarGrabHovered, T(Theme.ColGoldMid,   ImGuiCol.ScrollbarGrabHovered));
        ImGui.PushStyleColor(ImGuiCol.ScrollbarGrabActive,  T(Theme.ColGold,      ImGuiCol.ScrollbarGrabActive));
        ImGui.PushStyleColor(ImGuiCol.ResizeGrip,           T(Theme.ColGoldSub,   ImGuiCol.ResizeGrip));
        ImGui.PushStyleColor(ImGuiCol.ResizeGripHovered,    T(Theme.ColGoldMid,   ImGuiCol.ResizeGripHovered));
        ImGui.PushStyleColor(ImGuiCol.ResizeGripActive,     T(Theme.ColGold,      ImGuiCol.ResizeGripActive));
    }
    internal static void PopWindowTheme() => ImGui.PopStyleColor(13);

    internal static void PushPopupTheme()
    {
        ImGui.PushStyleColor(ImGuiCol.Text,          T(Theme.ColWhite,     ImGuiCol.Text));
        ImGui.PushStyleColor(ImGuiCol.WindowBg,      FadeT(Theme.ColSecondary, ImGuiCol.WindowBg));
        ImGui.PushStyleColor(ImGuiCol.TitleBg,       T(Theme.ColHighlight, ImGuiCol.TitleBg));
        ImGui.PushStyleColor(ImGuiCol.TitleBgActive, T(Theme.ColHighlight, ImGuiCol.TitleBgActive));
    }
    internal static void PopPopupTheme() => ImGui.PopStyleColor(4);

    internal static void PushTablePopupTheme()
    {
        PushPopupTheme();
        ImGui.PushStyleColor(ImGuiCol.TableBorderLight,  T(Theme.ColGoldMid, ImGuiCol.TableBorderLight));
        ImGui.PushStyleColor(ImGuiCol.TableBorderStrong, T(Theme.ColGold,    ImGuiCol.TableBorderStrong));
    }
    internal static void PopTablePopupTheme() => ImGui.PopStyleColor(6);

    // The idle resize grip is invisible on purpose so it does not sit on top of the plot
    internal static void PushChartWindowTheme()
    {
        ImGui.PushStyleColor(ImGuiCol.WindowBg,          FadeT(Theme.ColSecondary, ImGuiCol.WindowBg));
        ImGui.PushStyleColor(ImGuiCol.Text,              T(Theme.ColWhite,     ImGuiCol.Text));
        ImGui.PushStyleColor(ImGuiCol.TitleBg,           T(Theme.ColHighlight, ImGuiCol.TitleBg));
        ImGui.PushStyleColor(ImGuiCol.TitleBgActive,     T(Theme.ColHighlight, ImGuiCol.TitleBgActive));
        ImGui.PushStyleColor(ImGuiCol.FrameBg,           T(Theme.ColPrimary,   ImGuiCol.FrameBg));
        ImGui.PushStyleColor(ImGuiCol.ResizeGrip,        T(Vector4.Zero,       ImGuiCol.ResizeGrip));
        ImGui.PushStyleColor(ImGuiCol.ResizeGripHovered, T(Theme.ColGoldMid,   ImGuiCol.ResizeGripHovered));
        ImGui.PushStyleColor(ImGuiCol.ResizeGripActive,  T(Theme.ColGold,      ImGuiCol.ResizeGripActive));
    }
    internal static void PopChartWindowTheme() => ImGui.PopStyleColor(8);

    internal static void PushGoldButton()
    {
        ImGui.PushStyleColor(ImGuiCol.Button,        Theme.ColGoldSub);
        ImGui.PushStyleColor(ImGuiCol.ButtonHovered, Theme.ColGoldMid);
        ImGui.PushStyleColor(ImGuiCol.ButtonActive,  Theme.ColGold);
        ImGui.PushStyleColor(ImGuiCol.Text,          Theme.ColGold);
    }
    internal static void PopGoldButton() => ImGui.PopStyleColor(4);

    internal static void PushGreenButton()
    {
        ImGui.PushStyleColor(ImGuiCol.Button,        Theme.ColGreenSub);
        ImGui.PushStyleColor(ImGuiCol.ButtonHovered, Theme.ColGreenMid);
        ImGui.PushStyleColor(ImGuiCol.ButtonActive,  Theme.ColGreen);
        ImGui.PushStyleColor(ImGuiCol.Text,          Theme.ColGreen);
    }
    internal static void PopGreenButton() => ImGui.PopStyleColor(4);

    internal static void PushBlueButton()
    {
        ImGui.PushStyleColor(ImGuiCol.Button,        Theme.ColBlueSub);
        ImGui.PushStyleColor(ImGuiCol.ButtonHovered, Theme.ColBlueMid);
        ImGui.PushStyleColor(ImGuiCol.ButtonActive,  Theme.ColBlue);
        ImGui.PushStyleColor(ImGuiCol.Text,          Theme.ColBlue);
    }
    internal static void PopBlueButton() => ImGui.PopStyleColor(4);

    internal static void PushGreyButton()
    {
        ImGui.PushStyleColor(ImGuiCol.Button,        T(Theme.ColGrey,    ImGuiCol.Button));
        ImGui.PushStyleColor(ImGuiCol.ButtonHovered, T(Theme.ColGreyHov, ImGuiCol.ButtonHovered));
        ImGui.PushStyleColor(ImGuiCol.ButtonActive,  T(Theme.ColGreyAct, ImGuiCol.ButtonActive));
        ImGui.PushStyleColor(ImGuiCol.Text,          T(Theme.ColWhite,   ImGuiCol.Text));
    }
    internal static void PopGreyButton() => ImGui.PopStyleColor(4);

    internal static void GoldText(string text)
    {
        ImGui.PushStyleColor(ImGuiCol.Text, T(Theme.ColGold, ImGuiCol.Text));
        ImGui.TextUnformatted(text);
        ImGui.PopStyleColor();
    }

    // Green and red stay coloured in both modes; with the custom theme off they follow Dalamud's style editor
    internal static void GreenText(string text) => ColoredText(Theme.ColGreen, text);

    internal static void RedText(string text) => ColoredText(Theme.ColRed, text);

    // SetTooltip treats its argument as a format string, so player text with % would garble or crash
    internal static void Tooltip(string text)
    {
        ImGui.BeginTooltip();
        ImGui.TextUnformatted(text);
        ImGui.EndTooltip();
    }

    internal static void TooltipOnHover(string text)
    {
        if (ImGui.IsItemHovered()) Tooltip(text);
    }

    // Puts the next item on the current line, pushed to the right edge so `text` ends flush with it
    internal static void SameLineRight(string text)
    {
        ImGui.SameLine();
        var offset = ImGui.GetContentRegionAvail().X - ImGui.CalcTextSize(text).X;
        if (offset > 0) ImGui.SetCursorPosX(ImGui.GetCursorPosX() + offset);
    }

    // Gold track and grab, matching the gold progress bars
    internal static void PushGoldSlider()
    {
        ImGui.PushStyleColor(ImGuiCol.FrameBg,          T(Theme.ColGoldSub, ImGuiCol.FrameBg));
        ImGui.PushStyleColor(ImGuiCol.FrameBgHovered,   T(Theme.ColGoldSub, ImGuiCol.FrameBgHovered));
        ImGui.PushStyleColor(ImGuiCol.FrameBgActive,    T(Theme.ColGoldSub, ImGuiCol.FrameBgActive));
        ImGui.PushStyleColor(ImGuiCol.SliderGrab,       T(Theme.ColGoldMid, ImGuiCol.SliderGrab));
        ImGui.PushStyleColor(ImGuiCol.SliderGrabActive, T(Theme.ColGold,    ImGuiCol.SliderGrabActive));
    }
    internal static void PopGoldSlider() => ImGui.PopStyleColor(5);

    internal static void PushTableHeader()
    {
        ImGui.PushStyleColor(ImGuiCol.TableHeaderBg, FadeT(Theme.ColPrimary, ImGuiCol.TableHeaderBg));
        ImGui.PushStyleColor(ImGuiCol.Text,          Theme.ColGold);
    }
    internal static void PopTableHeader() => ImGui.PopStyleColor(2);

    // The gold header row every themed table uses
    internal static void TableHeadersRow()
    {
        PushTableHeader();
        ImGui.TableHeadersRow();
        PopTableHeader();
    }

    internal static void PushSearchInput()
    {
        ImGui.PushStyleColor(ImGuiCol.Border, T(Theme.ColGoldMid, ImGuiCol.Border));
        ImGui.PushStyleVar(ImGuiStyleVar.FrameBorderSize, 1f);
    }
    internal static void PopSearchInput()
    {
        ImGui.PopStyleVar();
        ImGui.PopStyleColor();
    }

    // Gold border and gold-highlighted rows but white text; an all-gold combo reads as overdone
    internal static void PushGoldCombo()
    {
        ImGui.PushStyleColor(ImGuiCol.Text,          T(Theme.ColWhite,   ImGuiCol.Text));
        ImGui.PushStyleColor(ImGuiCol.Border,        T(Theme.ColGoldMid, ImGuiCol.Border));
        ImGui.PushStyleColor(ImGuiCol.PopupBg,       FadeT(Theme.ColSecondary, ImGuiCol.PopupBg));
        ImGui.PushStyleColor(ImGuiCol.HeaderHovered, T(Theme.ColGoldMid, ImGuiCol.HeaderHovered));
        ImGui.PushStyleColor(ImGuiCol.HeaderActive,  T(Theme.ColGold,    ImGuiCol.HeaderActive));
        ImGui.PushStyleVar(ImGuiStyleVar.FrameBorderSize, 1f);
    }
    internal static void PopGoldCombo()
    {
        ImGui.PopStyleColor(5);
        ImGui.PopStyleVar();
    }

    // Same gold checkbox as ConfigWindow's private PushCheckbox, for NotesWindow
    internal static void PushGoldCheckbox()
    {
        ImGui.PushStyleColor(ImGuiCol.CheckMark, T(Theme.ColGold, ImGuiCol.CheckMark));
        ImGui.PushStyleColor(ImGuiCol.Border,    T(Theme.ColGold, ImGuiCol.Border));
        ImGui.PushStyleVar(ImGuiStyleVar.FrameBorderSize, 1f);
    }
    internal static void PopGoldCheckbox()
    {
        ImGui.PopStyleColor(2);
        ImGui.PopStyleVar();
    }

    internal static void CenterCursorForWidth(float width) =>
        ImGui.SetCursorPosX(ImGui.GetCursorPosX() + (ImGui.GetContentRegionAvail().X - width) * 0.5f);

    // ── Toast notifications ───────────────────────────────────────────────────

    private const float ToastMaxWidth    = 440f;
    private const float ToastMinWidth    = 160f;
    private const float ToastPadX       = 10f;
    private const float ToastTitlePadY  = 6f;
    private const float ToastContentPadY = 8f;
    private const float ToastGap        = 8f;
    private const float ToastAnimSpeed  = 5f;
    private const float ToastXBtnSize   = 17f;
    private const float ToastXBtnPad    = 8f;
    private const float ToastProgressH  = 3f;

    private sealed class HfToast
    {
        public string   Title     = string.Empty;
        public string   Message   = string.Empty;
        public float    Width     = 0f;   // 0 = auto-size per-line; >0 = fixed exact width
        public float    Alpha;
        public bool     AnimOut;
        public bool     Hovered;
        public DateTime CreatedAt = DateTime.UtcNow;
        public DateTime ExpiresAt;
    }

    private static readonly List<HfToast> _toasts    = [];
    private static readonly object        _toastLock = new();

    // Short toasts confirm a quick action (copied to clipboard); the default suits news the player should read
    internal const float ToastShortSec   = 3f;
    internal const float ToastDefaultSec = 6f;

    internal static void ShowToast(string title, string message = "", float durationSec = ToastDefaultSec, float width = 0f)
    {
        lock (_toastLock)
            _toasts.Add(new HfToast
            {
                Title     = title,
                Message   = message,
                Width     = width,
                ExpiresAt = DateTime.UtcNow.AddSeconds(durationSec),
            });
    }

    internal static void DrawToasts()
    {
        lock (_toastLock)
        {
            var dt = ImGui.GetIO().DeltaTime;

            for (int i = _toasts.Count - 1; i >= 0; i--)
            {
                var t = _toasts[i];
                // Hovering pauses the timer by sliding ExpiresAt forward
                if (t.Hovered && !t.AnimOut)
                    t.ExpiresAt += TimeSpan.FromSeconds(dt);
                if (!t.AnimOut && DateTime.UtcNow >= t.ExpiresAt) t.AnimOut = true;
                t.Alpha = Math.Clamp(t.Alpha + (t.AnimOut ? -1f : 1f) * dt * ToastAnimSpeed, 0f, 1f);
                if (t.AnimOut && t.Alpha <= 0f) _toasts.RemoveAt(i);
            }

            if (_toasts.Count == 0) return;

            var   s    = ImGuiHelpers.GlobalScale;
            var   vp   = ImGui.GetMainViewport();
            float padX = ToastPadX * s;
            float gap  = ToastGap  * s;

            var   widths  = new float[_toasts.Count];
            var   heights = new float[_toasts.Count];
            for (int i = 0; i < _toasts.Count; i++)
                widths[i] = ToastCalcWidth(_toasts[i], s, padX);

            float totalH = (_toasts.Count - 1) * gap;
            for (int i = 0; i < _toasts.Count; i++)
            {
                heights[i] = ToastCalcHeight(_toasts[i], widths[i], s);
                totalH += heights[i];
            }

            float maxW = widths.Max();

            ImGui.SetNextWindowPos(new Vector2(vp.WorkPos.X + vp.WorkSize.X - maxW, vp.WorkPos.Y), ImGuiCond.Always);
            ImGui.SetNextWindowSize(new Vector2(maxW, vp.WorkSize.Y), ImGuiCond.Always);
            ImGui.SetNextWindowBgAlpha(0f);

            const ImGuiWindowFlags Flags =
                ImGuiWindowFlags.NoDecoration       |
                ImGuiWindowFlags.NoMove             |
                ImGuiWindowFlags.NoResize           |
                ImGuiWindowFlags.NoSavedSettings    |
                ImGuiWindowFlags.NoFocusOnAppearing |
                ImGuiWindowFlags.NoNav              |
                ImGuiWindowFlags.NoBackground       |
                ImGuiWindowFlags.NoScrollbar        |
                ImGuiWindowFlags.NoInputs;

            // Zero padding so cursor pos 0 is exactly the screen edge
            ImGui.PushStyleVar(ImGuiStyleVar.WindowPadding, Vector2.Zero);
            if (!ImGui.Begin("##hf_toasts", Flags)) { ImGui.PopStyleVar(); ImGui.End(); return; }
            ImGui.PopStyleVar();
            // Re-raised every frame so other windows never cover the toasts, without taking focus
            ImGuiP.BringWindowToDisplayFront(ImGuiP.GetCurrentWindow());

            float curY = (vp.WorkSize.Y - totalH) * 0.5f;
            for (int i = 0; i < _toasts.Count; i++)
            {
                float w = widths[i];
                float h = heights[i];
                ImGui.SetCursorPos(new Vector2(maxW - w, curY));
                ImGui.PushStyleVar(ImGuiStyleVar.WindowPadding, Vector2.Zero);
                bool ok = ImGui.BeginChild($"##ht{i}", new Vector2(w, h), false,
                    ImGuiWindowFlags.NoScrollbar | ImGuiWindowFlags.NoBackground);
                ImGui.PopStyleVar();
                if (ok) ToastDrawChild(_toasts[i], w, s);
                ImGui.EndChild();
                curY += h + gap;
            }

            ImGui.End();
        }
    }

    private static float ToastCalcWidth(HfToast t, float s, float padX)
    {
        // Explicit width wins; the caller may have glyphs ImGui cannot measure
        if (t.Width > 0f) return t.Width * s;

        // Measure each line independently so per-glyph measurement stays accurate
        float xArea = (ToastXBtnSize + ToastXBtnPad * 2f) * s;
        float best  = ImGui.CalcTextSize(t.Title).X + padX + xArea;

        if (!string.IsNullOrEmpty(t.Message))
        {
            foreach (var line in t.Message.Split('\n'))
            {
                float lw = ImGui.CalcTextSize(line.TrimEnd('\r')).X + padX * 2f;
                if (lw > best) best = lw;
            }
        }

        return Math.Clamp(best, ToastMinWidth * s, ToastMaxWidth * s);
    }

    private static float ToastCalcHeight(HfToast t, float w, float s)
    {
        float padX       = ToastPadX        * s;
        float titlePadY  = ToastTitlePadY   * s;
        float contentPadY = ToastContentPadY * s;
        float xArea      = (ToastXBtnSize + ToastXBtnPad * 2f) * s;

        float titleBarH = titlePadY + ImGui.CalcTextSize(t.Title, false, w - padX - xArea).Y + titlePadY;
        float h         = titleBarH;
        if (!string.IsNullOrEmpty(t.Message))
            h += contentPadY + ImGui.CalcTextSize(t.Message, false, w - padX * 2f).Y + contentPadY;
        h += ToastProgressH * s;
        return h;
    }

    private static void ToastDrawChild(HfToast t, float w, float s)
    {
        var   dl  = ImGui.GetWindowDrawList();
        var   pos = ImGui.GetWindowPos();
        var   sz  = ImGui.GetWindowSize();
        float a   = t.Alpha;

        float padX        = ToastPadX        * s;
        float titlePadY   = ToastTitlePadY   * s;
        float contentPadY = ToastContentPadY * s;
        float xArea       = (ToastXBtnSize + ToastXBtnPad * 2f) * s;
        float xBtnS       = ToastXBtnSize * s;
        float xBtnPad     = ToastXBtnPad  * s;

        float titleTextH = ImGui.CalcTextSize(t.Title, false, w - padX - xArea).Y;
        float titleBarH  = titlePadY + titleTextH + titlePadY;

        // Title bar
        dl.AddRectFilled(pos, new Vector2(pos.X + w, pos.Y + titleBarH), ToastU32(Theme.ColHighlight, a));

        // Content area
        float contentTop = titleBarH;
        float progressH  = ToastProgressH * s;
        if (!string.IsNullOrEmpty(t.Message))
            dl.AddRectFilled(
                new Vector2(pos.X, pos.Y + contentTop),
                new Vector2(pos.X + w, pos.Y + sz.Y - progressH),
                ToastU32(Theme.ColSecondary, a));

        // X dismiss button, vertically centred in the title bar
        var  xMin     = new Vector2(pos.X + w - xBtnPad - xBtnS, pos.Y + (titleBarH - xBtnS) * 0.5f);
        var  xMax     = new Vector2(xMin.X + xBtnS, xMin.Y + xBtnS);
        var  mouse    = ImGui.GetIO().MousePos;
        bool xHovered = mouse.X >= xMin.X && mouse.X <= xMax.X && mouse.Y >= xMin.Y && mouse.Y <= xMax.Y;

        if (xHovered && ImGui.GetIO().MouseClicked[0] && !t.AnimOut) t.AnimOut = true;
        if (xHovered) dl.AddRectFilled(xMin, xMax, ToastU32(Theme.ColGold, 0.2f * a));

        float xi  = 4f * s;
        uint  xc  = ToastU32(xHovered ? Theme.ColGold : Theme.ColGoldMid, a);
        dl.AddLine(new Vector2(xMin.X + xi, xMin.Y + xi), new Vector2(xMax.X - xi, xMax.Y - xi), xc, 1.5f * s);
        dl.AddLine(new Vector2(xMax.X - xi, xMin.Y + xi), new Vector2(xMin.X + xi, xMax.Y - xi), xc, 1.5f * s);

        ImGui.SetCursorPos(new Vector2(padX, titlePadY));
        ImGui.PushTextWrapPos(w - padX - xArea);
        ImGui.PushStyleColor(ImGuiCol.Text, Theme.ColGold with { W = a });
        ImGui.TextWrapped(t.Title);
        ImGui.PopStyleColor();
        ImGui.PopTextWrapPos();

        if (!string.IsNullOrEmpty(t.Message))
        {
            ImGui.SetCursorPos(new Vector2(padX, contentTop + contentPadY));
            ImGui.PushTextWrapPos(w - padX);
            ImGui.PushStyleColor(ImGuiCol.Text, Theme.ColWhiteDim with { W = a });
            ImGui.TextWrapped(t.Message);
            ImGui.PopStyleColor();
            ImGui.PopTextWrapPos();
        }

        // Progress bar
        float totalSec = (float)(t.ExpiresAt - t.CreatedAt).TotalSeconds;
        float elapsed  = (float)(DateTime.UtcNow - t.CreatedAt).TotalSeconds;
        float progress = t.AnimOut ? 0f : Math.Clamp(1f - elapsed / totalSec, 0f, 1f);
        float barY     = pos.Y + sz.Y - progressH;

        dl.AddRectFilled(new Vector2(pos.X, barY), new Vector2(pos.X + w, barY + progressH),
            ToastU32(Theme.ColGold, 0.15f * a));
        if (progress > 0f)
            dl.AddRectFilled(new Vector2(pos.X, barY), new Vector2(pos.X + w * progress, barY + progressH),
                ToastU32(Theme.ColGold, 0.65f * a));

        t.Hovered = mouse.X >= pos.X && mouse.X <= pos.X + sz.X
                 && mouse.Y >= pos.Y && mouse.Y <= pos.Y + sz.Y;
        if (t.Hovered && ImGui.GetIO().MouseClicked[2] && !t.AnimOut) t.AnimOut = true;
    }

    private static uint ToastU32(Vector4 c, float a) =>
        ImGui.ColorConvertFloat4ToU32(c with { W = Math.Clamp(a, 0f, 1f) });

    // ── Overlay draw helpers ──────────────────────────────────────────────────

    internal static (float expand, float alpha) CalcPulse(
        float maxPx = 15f, float period = 2f, float active = 0.7f, float maxAlpha = 0.75f)
    {
        var phase = (float)(ImGui.GetTime() % period) / period;
        if (phase >= active) return (0f, 0f);
        var t = phase / active;
        return (t * maxPx, maxAlpha * (1f - t));
    }

    internal static void DrawHighlightRect(ImDrawListPtr dl, Vector2 min, Vector2 max,
        float rounding, Vector4 color, string? text = null, bool pulse = true, float scale = 1f, float progress = 1f)
    {
        if (progress >= 1f)
        {
            dl.AddRectFilled(min, max, ImGui.ColorConvertFloat4ToU32(color with { W = 0.25f }), rounding);
        }
        else
        {
            // Progress bar fill: full strength up to the split, faint for the rest
            var split = min.X + (max.X - min.X) * Math.Clamp(progress, 0f, 1f);
            dl.AddRectFilled(min, new Vector2(split, max.Y), ImGui.ColorConvertFloat4ToU32(color with { W = 0.4f }), rounding, ImDrawFlags.RoundCornersLeft);
            dl.AddRectFilled(new Vector2(split, min.Y), max, ImGui.ColorConvertFloat4ToU32(color with { W = 0.1f }), rounding, ImDrawFlags.RoundCornersRight);
        }
        dl.AddRect(min, max, ImGui.ColorConvertFloat4ToU32(color), rounding);

        if (pulse)
        {
            var (expand, baseAlpha) = CalcPulse();
            if (baseAlpha > 0.005f)
            {
                for (var i = 0; i <= 8; i++)
                {
                    var frac  = (float)i / 8;
                    var size  = expand * frac * scale;
                    var alpha = baseAlpha * (1f - frac);
                    if (alpha < 0.005f) continue;
                    dl.AddRect(
                        min - new Vector2(size),
                        max + new Vector2(size),
                        ImGui.ColorConvertFloat4ToU32(color with { W = alpha }),
                        rounding + size);
                }
            }
        }

        if (text != null)
        {
            var textSize = ImGui.CalcTextSize(text);
            var textPos  = new Vector2(
                max.X - 5f - textSize.X,
                min.Y + ((max.Y - min.Y) - textSize.Y) / 2f);
            DrawTextShadowed(dl, text, textPos);
        }
    }

    // Thickness > 1 draws a solid core ring plus a half-faded outer ring for a smooth edge.
    // Position is pixel-snapped; text on a half pixel blurs.
    internal static void DrawTextShadowed(ImDrawListPtr dl, string text, Vector2 pos, int thickness = 1)
    {
        pos = Vector2.Round(pos);
        var white = ImGui.ColorConvertFloat4ToU32(Theme.ColWhite);
        if (thickness <= 1)
        {
            var shadow = ImGui.ColorConvertFloat4ToU32(new Vector4(0f, 0f, 0f, 1f));
            for (var dx = -1; dx <= 1; dx++)
            for (var dy = -1; dy <= 1; dy++)
                if (dx != 0 || dy != 0)
                    dl.AddText(pos + new Vector2(dx, dy), shadow, text);
            dl.AddText(pos, white, text);
            return;
        }

        var outer  = ImGui.ColorConvertFloat4ToU32(new Vector4(0f, 0f, 0f, 0.5f));
        var inner  = ImGui.ColorConvertFloat4ToU32(new Vector4(0f, 0f, 0f, 1f));
        var core   = thickness - 0.5f;
        var radius = thickness + 0.5f;
        for (var pass = 0; pass < 2; pass++)
        for (var dx = -thickness; dx <= thickness; dx++)
        for (var dy = -thickness; dy <= thickness; dy++)
        {
            var dist   = MathF.Sqrt(dx * dx + dy * dy);
            var isCore = dist <= core;
            if (dist == 0 || dist > radius || isCore != (pass == 1)) continue;
            dl.AddText(pos + new Vector2(dx, dy), isCore ? inner : outer, text);
        }
        dl.AddText(pos, white, text);
    }

    internal static unsafe Vector2 GetNodePosition(AtkResNode* node)
    {
        var pos = new Vector2(node->X, node->Y);
        var par = node->ParentNode;
        while (par != null)
        {
            pos *= new Vector2(par->ScaleX, par->ScaleY);
            pos += new Vector2(par->X,      par->Y);
            par  = par->ParentNode;
        }
        return pos;
    }

    // An addon callback carrying one or two ints, the shape most menus and lists answer to
    internal static unsafe void FireIntCallback(AtkUnitBase* addon, int a)
    {
        var value = new AtkValue { Type = AtkValueType.Int, Int = a };
        addon->FireCallback(1, &value, true);
    }

    internal static unsafe void FireIntCallback(AtkUnitBase* addon, int a, int b)
    {
        Span<AtkValue> values = stackalloc AtkValue[2];
        values[0] = new AtkValue { Type = AtkValueType.Int, Int = a };
        values[1] = new AtkValue { Type = AtkValueType.Int, Int = b };
        fixed (AtkValue* ptr = values)
            addon->FireCallback(2, ptr, true);
    }

    // Nearest targetable object within range that matches, or null
    internal static IGameObject? FindNearest(IObjectTable objectTable, Vector3 from, float range, Func<IGameObject, bool> predicate)
    {
        IGameObject? best = null;
        var bestDistSq = range * range;
        foreach (var obj in objectTable)
        {
            if (!obj.IsTargetable || !predicate(obj)) continue;
            var distSq = Vector3.DistanceSquared(from, obj.Position);
            if (distSq >= bestDistSq) continue;
            bestDistSq = distSq;
            best = obj;
        }
        return best;
    }

    internal static void StopAutoMove() => ExecuteCommand("/automove off");

    // Screen rect of one party list row, inset to sit inside the game's own row highlight.
    // Rounding is already scaled. False when that row has no glow node to measure.
    internal static unsafe bool TryGetPartyRowRect(AddonPartyList* party, int index,
        out Vector2 min, out Vector2 max, out float rounding, out float scale)
    {
        min = max = default;
        scale    = party->Scale;
        rounding = 10f * scale;
        var glow = (AtkResNode*)party->PartyMembers[index].TargetGlow;
        if (glow == null) return false;
        min = GetNodePosition(glow) + new Vector2(5f, 5f) * scale + ImGui.GetMainViewport().Pos;
        max = min + (new Vector2(glow->Width, glow->Height) - new Vector2(8f, 10f)) * scale;
        return true;
    }

    // The named addon, or null when it is missing or not actually on screen
    internal static unsafe AtkUnitBase* GetVisibleAddon(IGameGui gameGui, string name)
    {
        var addon = (AtkUnitBase*)gameGui.GetAddonByName(name).Address;
        return addon != null && IsAddonVisible(addon) ? addon : null;
    }

    internal static unsafe bool IsAddonVisible(AtkUnitBase* addon)
    {
        if (!addon->IsVisible || addon->RootNode is null || !addon->RootNode->IsVisible()) return false;
        if ((addon->VisibilityFlags & 5) is not 0) return false;
        return true;
    }

    // Whether a visible game window other than `ignore` covers any of this screen rect. Read from the windows' own nodes,
    // since the game's hover state stops updating while an ImGui window holds the mouse.
    internal static unsafe bool IsGameUiOver(Vector2 screenMin, Vector2 screenMax, AtkUnitBase* ignore)
    {
        var stage = AtkStage.Instance();
        if (stage == null || stage->RaptureAtkUnitManager == null) return false;
        var viewport = ImGui.GetMainViewport().Pos;
        var rectMin  = screenMin - viewport;
        var rectMax  = screenMax - viewport;
        ref var list = ref stage->RaptureAtkUnitManager->AtkUnitManager.AllLoadedUnitsList;
        for (var i = 0; i < list.Count; i++)
        {
            var addon = list.Entries[i].Value;
            if (addon == null || addon == ignore || !IsAddonVisible(addon)) continue;
            if (HasInputAreaOver(addon, rectMin, rectMax)) return true;
        }
        return false;
    }

    // Collision nodes in the addon's own tree, and window frames, which keep their collision inside the window
    // component; the component node itself is measured, since its position resolves through the addon
    private static unsafe bool HasInputAreaOver(AtkUnitBase* addon, Vector2 rectMin, Vector2 rectMax)
    {
        for (var i = 0; i < addon->UldManager.NodeListCount; i++)
        {
            var node = addon->UldManager.NodeList[i];
            if (node == null) continue;
            var isArea = node->Type == NodeType.Collision;
            if (!isArea && (int)node->Type >= 1000)
            {
                var component = ((AtkComponentNode*)node)->Component;
                isArea = component != null && component->GetComponentType() == ComponentType.Window;
            }
            if (!isArea) continue;

            var min = GetNodePosition(node);
            var max = min + new Vector2(node->Width, node->Height) * addon->Scale;
            if (min.X < rectMax.X && min.Y < rectMax.Y && max.X > rectMin.X && max.Y > rectMin.Y && IsNodeShown(node))
                return true;
        }
        return false;
    }

    private static unsafe bool IsNodeShown(AtkResNode* node)
    {
        for (var current = node; current != null; current = current->ParentNode)
            if (!current->IsVisible()) return false;
        return true;
    }

    internal static unsafe void ExecuteCommand(string command)
    {
        var uiModule = UIModule.Instance();
        if (uiModule == null) return;
        var shellModule = uiModule->GetRaptureShellModule();
        if (shellModule == null) return;
        var str = Utf8String.FromString(command);
        shellModule->ExecuteCommandInner(str, uiModule);
        str->Dtor(true);
    }

    // For commands that only accept placeholders (/blacklist add, /partycmd add): targets obj, runs
    // with <t>, restores the target. <t> resolves synchronously, so the swap never shows.
    internal static void ExecuteCommandOnTarget(ITargetManager targetManager, IGameObject obj, string commandWithT)
    {
        var previous = targetManager.Target;
        targetManager.Target = obj;
        ExecuteCommand(commandWithT);
        targetManager.Target = previous;
    }

    // Choice popups are SelectIconString when any entry has an icon (e.g. a city aetheryte menu),
    // else SelectString; same PopupMenu at different offsets. EntryCount > 0 marks the open one,
    // since IsAddonVisible is unreliable for these.
    internal static unsafe bool TryGetOpenSelectMenu(IGameGui gameGui, out AtkUnitBase* addon, out List<string> entries)
    {
        var selectString = (AddonSelectString*)gameGui.GetAddonByName("SelectString").Address;
        if (selectString != null && selectString->PopupMenu.PopupMenu.EntryCount > 0)
        {
            addon   = (AtkUnitBase*)selectString;
            entries = ReadPopupEntries(&selectString->PopupMenu.PopupMenu);
            return true;
        }

        var selectIconString = (AddonSelectIconString*)gameGui.GetAddonByName("SelectIconString").Address;
        if (selectIconString != null && selectIconString->PopupMenu.PopupMenu.EntryCount > 0)
        {
            addon   = (AtkUnitBase*)selectIconString;
            entries = ReadPopupEntries(&selectIconString->PopupMenu.PopupMenu);
            return true;
        }

        addon   = null;
        entries = [];
        return false;
    }

    private static unsafe List<string> ReadPopupEntries(PopupMenu* popup)
    {
        var list = new List<string>();
        for (var i = 0; i < popup->EntryCount; i++)
        {
            var ptr = popup->EntryNames[i];
            if (!ptr.HasValue) continue;
            list.Add(ptr.ToString());
        }
        return list;
    }

    // Same synthetic click as ECommons' ClickAddonButton: replays the button's registered event
    internal static unsafe void ClickButton(AtkUnitBase* addon, AtkComponentButton* button)
    {
        var res = &button->AtkComponentBase.OwnerNode->AtkResNode;
        var evt = res->AtkEventManager.Event;
        if (evt == null) return;
        addon->ReceiveEvent(evt->State.EventType, (int)evt->Param, evt, null);
    }
}
