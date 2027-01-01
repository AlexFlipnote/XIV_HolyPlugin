using System;

namespace HoliestFluffiness.Handlers;

// One running combo and the total shown with it. There's one for what you get and one for what you give
public sealed class PatCombo
{
    public int  Count   { get; private set; }
    public PatKind Kind { get; private set; } // the latest one, a combo can mix them
    public long HitTick { get; private set; }
    public long EndTick { get; private set; } // 0 while it still runs

    public int     Total     { get; private set; }
    public PatKind TotalKind { get; private set; }
    public long    TotalTick { get; private set; }

    public bool IsCombo => Count >= PatHandler.MinCombo;
    private bool Running => Count > 0 && EndTick == 0;

    // 1 right after a hit, 0 when the combo is over
    public float TimeLeft(long windowMs) =>
        Running ? Math.Clamp(1f - (Environment.TickCount64 - HitTick) / (float)windowMs, 0f, 1f) : 0f;

    public void Hit(PatKind kind)
    {
        Kind    = kind;
        Count   = Running ? Count + 1 : 1;
        HitTick = Environment.TickCount64;
        EndTick = 0;
    }

    // True once, when the time runs out
    public bool EndIfOver(long windowMs)
    {
        var now = Environment.TickCount64;
        if (!Running || now - HitTick < windowMs) return false;
        EndTick = now;
        return true;
    }

    public void ShowTotal(PatKind kind, int total)
    {
        Total     = total;
        TotalKind = kind;
        TotalTick = Environment.TickCount64;
    }

    public void Reset()
    {
        Count     = 0;
        EndTick   = 0;
        TotalTick = 0;
    }
}
