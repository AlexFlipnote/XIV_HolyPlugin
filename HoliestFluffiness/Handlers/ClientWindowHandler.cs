using System;
using System.Diagnostics;
using System.Runtime.InteropServices;
using Dalamud.Game.Chat;
using Dalamud.Game.ClientState.Conditions;
using Dalamud.Game.Text;
using Dalamud.Plugin.Services;

namespace HoliestFluffiness.Handlers;

// The game's own OS window: its title (custom prefix, "Name @ World" after login) and taskbar flashing
// on events the player may want to come back for (tells, alarms, combat, countdowns, ready checks).
public sealed class ClientWindowHandler : IDisposable
{
    // LogMessage row for the in-game alarm going off
    private const uint AlarmLogMessageId = 3906;

    private readonly Configuration config;
    private readonly IFramework    framework;
    private readonly IObjectTable  objectTable;
    private readonly IChatGui      chatGui;
    private readonly ICondition    condition;
    private readonly string        originalTitle;

    // World only changes on zone transitions and object table lookups allocate, so poll once a second
    private readonly Throttle titlePoll = new(1000);
    private uint? lastTitleWorldId;

    public nint Handle { get; }

    public ClientWindowHandler(Configuration config, IFramework framework, IObjectTable objectTable, IChatGui chatGui, ICondition condition)
    {
        this.config      = config;
        this.framework   = framework;
        this.objectTable = objectTable;
        this.chatGui     = chatGui;
        this.condition   = condition;

        using var proc = Process.GetCurrentProcess();
        Handle        = proc.MainWindowHandle;
        originalTitle = proc.MainWindowTitle;
        ApplyTitle();

        framework.Update          += OnFrameworkUpdate;
        chatGui.ChatMessage       += OnChatMessage;
        chatGui.LogMessage        += OnLogMessage;
        condition.ConditionChange += OnConditionChange;
    }

    // ── Title ─────────────────────────────────────────────────────────────────

    // The prefix alone (or the game's default); used while logged out and when "append name" is off
    public void ApplyTitle()
    {
        var prefix = config.ClientTitlePrefix.Trim();
        SetWindowText(Handle, string.IsNullOrEmpty(prefix) ? GameConstants.DefaultWindowTitle : prefix);
    }

    // Prefix plus "Name @ World" when logged in and enabled; called on login and when the settings change
    public void UpdateTitle()
    {
        if (!config.ClientAppendNameOnLogin) { ApplyTitle(); return; }
        if (objectTable.LocalPlayer is not { } player) { ApplyTitle(); return; }
        var world  = player.CurrentWorld.ValueNullable?.Name.ExtractText() ?? "";
        var prefix = config.ClientTitlePrefix.Trim();
        SetWindowText(Handle, string.IsNullOrEmpty(prefix)
            ? $"{player.Name.TextValue} @ {world}"
            : $"{prefix} / {player.Name.TextValue} @ {world}");
    }

    public void OnLogout()
    {
        lastTitleWorldId = null;
        ApplyTitle();
    }

    private void OnFrameworkUpdate(IFramework fw)
    {
        if (!config.ClientAppendNameOnLogin || !titlePoll.Due()) return;

        var rowId   = objectTable.LocalPlayer?.CurrentWorld.RowId ?? 0;
        var worldId = rowId != 0 ? (uint?)rowId : null;
        if (worldId == lastTitleWorldId) return;
        lastTitleWorldId = worldId;
        UpdateTitle();
    }

    // ── Taskbar flash ─────────────────────────────────────────────────────────

    // Flashes until the window is focused; does nothing while it already is
    public void Flash()
    {
        if (GetForegroundWindow() == Handle) return;
        var fi = new FLASHWINFO
        {
            cbSize    = (uint)Marshal.SizeOf<FLASHWINFO>(),
            hwnd      = Handle,
            dwFlags   = FLASHW_ALL | FLASHW_TIMERNOFG,
            uCount    = uint.MaxValue,
            dwTimeout = 0,
        };
        FlashWindowEx(ref fi);
    }

    private void OnChatMessage(IHandleableChatMessage message)
    {
        if (config.ClientFlashOnTell && message.LogKind == XivChatType.TellIncoming)
            Flash();
    }

    private void OnLogMessage(ILogMessage message)
    {
        if (config.ClientFlashOnAlarm && message.LogMessageId == AlarmLogMessageId)
            Flash();
    }

    private void OnConditionChange(ConditionFlag flag, bool value)
    {
        if (config.ClientFlashOnCombat && flag == ConditionFlag.InCombat && value)
            Flash();
    }

    public void Dispose()
    {
        framework.Update          -= OnFrameworkUpdate;
        chatGui.ChatMessage       -= OnChatMessage;
        chatGui.LogMessage        -= OnLogMessage;
        condition.ConditionChange -= OnConditionChange;
        SetWindowText(Handle, originalTitle);
    }

    [DllImport("user32.dll", SetLastError = true, CharSet = CharSet.Unicode)]
    private static extern bool SetWindowText(nint hwnd, string lpString);

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool FlashWindowEx(ref FLASHWINFO pwfi);

    [DllImport("user32.dll", ExactSpelling = true)]
    private static extern nint GetForegroundWindow();

    [StructLayout(LayoutKind.Sequential)]
    private struct FLASHWINFO
    {
        public uint cbSize;
        public nint hwnd;
        public uint dwFlags;
        public uint uCount;
        public uint dwTimeout;
    }

    private const uint FLASHW_ALL       = 3;
    private const uint FLASHW_TIMERNOFG = 12;
}
