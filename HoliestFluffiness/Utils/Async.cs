using System;
using System.Threading;
using System.Threading.Tasks;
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
}
