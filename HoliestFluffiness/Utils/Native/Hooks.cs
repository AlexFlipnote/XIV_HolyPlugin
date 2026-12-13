using System;
using System.Runtime.CompilerServices;
using Dalamud.Hooking;
using Dalamud.Plugin.Services;

namespace HoliestFluffiness;

// Hook creation that records every hook for /hdebug and never throws
internal static class Hooks
{
    // Null instead of throwing, so one moved signature disables one feature, not the plugin
    internal static Hook<T>? TryCreate<T>(nint address, T detour, IGameInteropProvider gameInterop,
        IPluginLog log, string failureMessage, bool enable = true,
        [CallerFilePath] string callerFile = "") where T : Delegate =>
        Create(() =>
        {
            // ClientStructs leaves an unresolved function pointer at 0 instead of throwing
            if (address == 0) throw new InvalidOperationException("ClientStructs did not resolve the address");
            return gameInterop.HookFromAddress(address, detour);
        }, log, failureMessage, enable, callerFile);

    // Same contract as TryCreate, for addresses coming from Sigs.cs rather than ClientStructs
    internal static Hook<T>? TryCreateFromSignature<T>(string signature, T detour, IGameInteropProvider gameInterop,
        IPluginLog log, string failureMessage, bool enable = true,
        [CallerFilePath] string callerFile = "") where T : Delegate =>
        Create(() => gameInterop.HookFromSignature(signature, detour), log, failureMessage, enable, callerFile);

    // Enables or disables a hook that may have failed to create; a no-op when already in that state
    internal static void SetEnabled<T>(this Hook<T>? hook, bool enabled) where T : Delegate
    {
        if (hook == null || hook.IsEnabled == enabled) return;
        if (enabled) hook.Enable();
        else hook.Disable();
    }

    private static Hook<T>? Create<T>(Func<Hook<T>> make, IPluginLog log, string failureMessage, bool enable,
        string callerFile) where T : Delegate
    {
        try
        {
            var hook = make();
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
}
