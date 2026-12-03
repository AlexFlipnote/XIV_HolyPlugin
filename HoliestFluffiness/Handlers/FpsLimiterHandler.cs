using System;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Threading;
using Dalamud.Game.ClientState.Objects.SubKinds;
using Dalamud.Plugin.Services;
using GameFramework = FFXIVClientStructs.FFXIV.Client.System.Framework.Framework;

namespace HoliestFluffiness.Handlers;

// Custom frame rate cap (the game only offers 30, 60 or none), paced by holding Framework.Update.
// Sleeps on a high resolution waitable timer and spins the last stretch so it doesn't drift with the
// 1ms scheduler tick. Separate background and AFK caps apply when inactive or /afk; the lower wins.
public sealed class FpsLimiterHandler : IDisposable
{
    public const int MinFps = 30;
    public const int MaxFps = 360;
    public const int MinBackgroundFps = 1;
    public const int MaxBackgroundFps = 60;

    // Final stretch spun instead of slept; covers timer wake jitter. Spinning burns a core, so keep it short,
    // and the background and AFK caps skip it since a fraction of a ms late does not matter there.
    private static readonly long SpinTicks = Stopwatch.Frequency / 4000; // 0.25ms
    // How long after the last wait we still call the cap "holding", so the colour does not flicker
    private static readonly long HoldTicks = Stopwatch.Frequency / 2;    // 500ms

    private readonly Configuration config;
    private readonly IFramework framework;
    private readonly IObjectTable objectTable;
    private readonly nint timer;

    private long nextFrame;
    private long lastWaitAt;
    private int lastTarget;


    // True while a cap is the thing deciding the frame rate: enabled and actually waiting
    public bool IsLimiting { get; private set; }

    // The cap currently in force (focused or background), 0 when none
    public int ActiveTarget { get; private set; }

    public FpsLimiterHandler(Configuration config, IFramework framework, IObjectTable objectTable)
    {
        this.config      = config;
        this.framework   = framework;
        this.objectTable = objectTable;

        timer = CreateWaitableTimerExW(nint.Zero, null, CreateWaitableTimerHighResolution, TimerAllAccess);
        framework.Update += OnUpdate;
    }

    private unsafe void OnUpdate(IFramework fw)
    {
        // Every user pays for this subscription, so with no cap configured it must cost two branches
        if (!config.FpsLimitEnabled && !config.FpsLimitBackgroundEnabled && !config.FpsLimitAfkEnabled)
        {
            if (lastTarget != 0) { ActiveTarget = lastTarget = 0; nextFrame = 0; IsLimiting = false; }
            return;
        }

        var gameFw = GameFramework.Instance();
        int? target = null;
        var precise = false;
        if (gameFw != null)
        {
            var inactive = gameFw->WindowInactive;
            // The object table hands out a wrapper per lookup; only pay for it when the AFK cap needs it
            var afk      = config.FpsLimitAfkEnabled && objectTable[0] is IPlayerCharacter pc && Common.IsAfk(pc);

            if (inactive && config.FpsLimitBackgroundEnabled)
                target = Math.Clamp(config.FpsLimitBackgroundTarget, MinBackgroundFps, MaxBackgroundFps);
            if (afk && config.FpsLimitAfkEnabled)
                target = Math.Min(target ?? int.MaxValue, Math.Clamp(config.FpsLimitAfkTarget, MinBackgroundFps, MaxBackgroundFps));
            // Focused cap only while focused; AFK without its own cap keeps it
            if (target == null && !inactive && config.FpsLimitEnabled)
            {
                target  = Math.Clamp(config.FpsLimitTarget, MinFps, MaxFps);
                precise = true;
            }
        }

        // Switching between caps starts a fresh schedule
        ActiveTarget = target ?? 0;
        if (ActiveTarget != lastTarget) nextFrame = 0;
        lastTarget = ActiveTarget;

        if (target == null)
        {
            nextFrame  = 0;
            IsLimiting = false;
            return;
        }

        var interval = Stopwatch.Frequency / target.Value;
        var now      = Stopwatch.GetTimestamp();

        // First frame, or we fell more than a frame behind (load screen, hitch): start fresh rather
        // than racing to catch up
        if (nextFrame == 0 || now - nextFrame > interval)
        {
            nextFrame  = now + interval;
            IsLimiting = now - lastWaitAt < HoldTicks;
            return;
        }

        if (now < nextFrame)
        {
            WaitUntil(nextFrame, precise);
            lastWaitAt = Stopwatch.GetTimestamp();
        }

        // Advance from the deadline, not from now, so the average lands on target
        nextFrame += interval;
        IsLimiting = Stopwatch.GetTimestamp() - lastWaitAt < HoldTicks;
    }

    private void WaitUntil(long deadline, bool precise)
    {
        var spin      = precise ? SpinTicks : 0;
        var remaining = deadline - Stopwatch.GetTimestamp();
        if (timer != nint.Zero && remaining > spin)
        {
            // Relative due time in 100ns units, negative means relative
            var sleepTicks = remaining - spin;
            var dueTime    = -(sleepTicks * 10_000_000 / Stopwatch.Frequency);
            if (dueTime < 0 && SetWaitableTimerEx(timer, ref dueTime, 0, nint.Zero, nint.Zero, nint.Zero, 0))
                _ = WaitForSingleObject(timer, Infinite);
        }
        else if (timer == nint.Zero)
        {
            // No high resolution timer (older Windows, Wine): coarse sleeps, leaving a wider spin margin
            var margin = precise ? Stopwatch.Frequency / 500 : 0; // 2ms
            while (deadline - Stopwatch.GetTimestamp() > margin)
                Thread.Sleep(1);
        }

        if (!precise) return;
        while (Stopwatch.GetTimestamp() < deadline)
            Thread.SpinWait(20);
    }

    public void Dispose()
    {
        framework.Update -= OnUpdate;
        if (timer != nint.Zero) CloseHandle(timer);
    }

    private const uint CreateWaitableTimerHighResolution = 0x00000002;
    private const uint TimerAllAccess                     = 0x001F0003;
    private const uint Infinite                           = 0xFFFFFFFF;

    [DllImport("kernel32.dll", SetLastError = true, CharSet = CharSet.Unicode)]
    private static extern nint CreateWaitableTimerExW(nint attributes, string? name, uint flags, uint access);

    [DllImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool SetWaitableTimerEx(nint timer, ref long dueTime, int period, nint completion,
        nint completionArg, nint wakeContext, uint tolerableDelay);

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern uint WaitForSingleObject(nint handle, uint milliseconds);

    [DllImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool CloseHandle(nint handle);
}
