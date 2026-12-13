using System;
using System.Threading;
using Dalamud.Plugin.Services;
using FFXIVClientStructs.FFXIV.Client.UI;

namespace HoliestFluffiness.Handlers;

public sealed class AntiAfkHandler : IDisposable
{
    private readonly Configuration config;
    private readonly IFramework framework;
    private readonly IObjectTable objectTable;
    private readonly IPluginLog log;
    private readonly IntPtr windowHandle;
    private CancellationTokenSource? cts;

    private const int  LControl   = 162;
    private readonly Random rng = new Random();

    public AntiAfkHandler(Configuration config, IFramework framework, IObjectTable objectTable, IPluginLog log, IntPtr windowHandle)
    {
        this.config       = config;
        this.framework    = framework;
        this.objectTable  = objectTable;
        this.log          = log;
        this.windowHandle = windowHandle;
        if (config.AntiAfkEnabled)
            Start();
    }

    public void SetEnabled(bool enabled)
    {
        if (enabled) Start();
        else Stop();
    }

    private void Start()
    {
        if (cts != null) return;
        cts = new CancellationTokenSource();
        var token = cts.Token;
        new Thread(() => Work(token)) { IsBackground = true, Name = "HF-AntiAfk" }.Start();
    }

    private void Stop()
    {
        var old = cts;
        cts = null;
        old?.Cancel();
        old?.Dispose();
    }

    private unsafe void Work(CancellationToken token)
    {
        while (true)
        {
            try
            {
                if (token.IsCancellationRequested) return;

                float maxTimer = 0f;
                bool  manualAfk = false;
                float jitter = (float)rng.NextDouble() * 5f;
                float effectiveLimit = Math.Max(0, config.AntiAfkTimerLimit - jitter);

                framework.RunOnFrameworkThread(() =>
                {
                    var ui = UIModule.Instance();
                    if (ui == null) return;
                    var m = ui->GetInputTimerModule();
                    if (m == null) return;
                    maxTimer = Math.Max(m->AfkTimer, Math.Max(m->ContentInputTimer, m->InputTimer));
                    if (config.AntiAfkRespectManualAfk)
                        manualAfk = objectTable.LocalPlayer is { } pc && Player.IsAfk(pc);
                }).GetAwaiter().GetResult();

                if (manualAfk)
                {
                    log.Debug("AntiAfk paused: player manually AFK");
                    token.WaitHandle.WaitOne(5000);
                    continue;
                }

                if (maxTimer > effectiveLimit)
                {
                    log.Debug("AntiAfk: keypress at {Timer:F1}s (limit {Limit:F1}s)", maxTimer, effectiveLimit);
                    NativeMethods.SendMessage(windowHandle, NativeMethods.WM_KEYDOWN, LControl, 0);
                    Thread.Sleep(50);
                    NativeMethods.SendMessage(windowHandle, NativeMethods.WM_KEYUP, LControl, 0);

                    token.WaitHandle.WaitOne(5000);
                }
                else
                {
                    float timeUntilLimit = effectiveLimit - maxTimer;
                    int sleepMs = (int)Math.Clamp(timeUntilLimit * 500, 1000, 10000);

                    log.Verbose("AntiAfk: sleeping for {Ms} ms", sleepMs);
                    token.WaitHandle.WaitOne(sleepMs);
                }
            }
            catch (ObjectDisposedException) { return; }
            catch (OperationCanceledException) { return; }
            catch (Exception ex)
            {
                log.Error(ex, "AntiAfk error");
                try { token.WaitHandle.WaitOne(5000); } // Safety wait on error
                catch (ObjectDisposedException) { return; }
            }
        }
    }

    public void Dispose() => Stop();
}
