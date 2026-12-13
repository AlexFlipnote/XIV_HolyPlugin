using System;
using System.Threading;
using Dalamud.Plugin.Services;

namespace HoliestFluffiness;

// Cancellation and delayed framework-thread work
internal static class Async
{
    internal static void CancelAndDispose(ref CancellationTokenSource? cts)
    {
        cts?.Cancel();
        cts?.Dispose();
        cts = null;
    }

    // Runs action on the framework thread after delayMs; a new call with the same slot cancels the
    // pending one, and so does CancelAndDispose on the slot.
    internal static void RunAfter(IFramework framework, ref CancellationTokenSource? slot, int delayMs, Action action)
    {
        CancelAndDispose(ref slot);
        slot = new CancellationTokenSource();
        _ = framework.RunOnTick(action, TimeSpan.FromMilliseconds(delayMs), cancellationToken: slot.Token);
    }
}
