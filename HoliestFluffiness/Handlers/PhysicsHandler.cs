using System;
using Dalamud.Hooking;
using Dalamud.Plugin.Services;
using FFXIVClientStructs.FFXIV.Client.Graphics.Physics;

namespace HoliestFluffiness.Handlers;

public sealed unsafe class PhysicsHandler : IDisposable
{
    private delegate void BoneSimulatorUpdateDelegate(nint a1, nint a2);
    private readonly Hook<BoneSimulatorUpdateDelegate>? hook;
    private readonly IFramework framework;
    private readonly Configuration config;

    private volatile bool disposed;
    private volatile bool executePhysics;
    private long expectedFrameTime;
    private long sliceStart, sliceEnd;
    private bool sliceRan;

    public bool IsEnabled => hook?.IsEnabled ?? false;

    public PhysicsHandler(Configuration config, IFramework framework, IGameInteropProvider gameInterop, IPluginLog log)
    {
        this.config    = config;
        this.framework = framework;
        // ClientStructs resolves BoneSimulator::Update, so no sig of our own
        hook = Hooks.TryCreate<BoneSimulatorUpdateDelegate>(
            (nint)BoneSimulator.MemberFunctionPointers.Update, Detour, gameInterop, log,
            "Physics: hook init failed.", enable: false);
        if (hook == null) return;

        Recalculate();
        if (config.PhysicsEnabled)
            EnableInternal();
    }

    // Called from the settings toggle, which stores and saves the config value itself
    public void SetEnabled(bool enabled)
    {
        if (enabled) EnableInternal();
        else DisableInternal();
    }

    private void EnableInternal()
    {
        // Without a hook the checkbox never ticks, so every click lands here again
        if (hook == null || hook.IsEnabled) return;
        hook.Enable();
        framework.Update += OnUpdate;
    }

    private void DisableInternal()
    {
        hook?.Disable();
        framework.Update -= OnUpdate;
    }

    public void Recalculate()
    {
        // The slider clamps this, but a hand-edited config.json must not divide by zero here
        var targetFps = Math.Clamp(config.PhysicsTargetFps, 1f, 240f);
        expectedFrameTime = (long)(TimeSpan.TicksPerSecond / targetFps);
        sliceStart = DateTime.UtcNow.Ticks;
        sliceEnd   = sliceStart + expectedFrameTime;
        sliceRan   = false;
    }

    private void OnUpdate(IFramework fw)
    {
        var now = DateTime.UtcNow.Ticks;
        while (now > sliceEnd)
        {
            sliceStart = sliceEnd + 1;
            sliceEnd   = sliceStart + expectedFrameTime;
            sliceRan   = false;
        }
        if (!sliceRan) { executePhysics = true;  sliceRan = true; }
        else           { executePhysics = false; }
    }

    private void Detour(nint a1, nint a2)
    {
        if (!disposed && executePhysics)
            hook!.Original(a1, a2);
    }

    public void Dispose()
    {
        disposed = true;
        framework.Update -= OnUpdate;
        hook?.Dispose();
    }
}
