using System;

namespace HoliestFluffiness;

// "At most once per interval" gate for per-frame work. A class, not a struct, so a readonly field can't
// silently copy it and make Due() always true.
internal sealed class Throttle(long intervalMs)
{
    private long nextMs;

    // True at most once per interval; the first call is always due
    public bool Due()
    {
        var now = Environment.TickCount64;
        if (now < nextMs) return false;
        nextMs = now + intervalMs;
        return true;
    }

    // Makes the next Due() true straight away
    public void Reset() => nextMs = 0;
}
