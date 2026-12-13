namespace HoliestFluffiness;

// Summary stats for the ping and FPS chart windows
internal static class SampleStats
{
    // Non-positive slots are ping timeouts or unfilled entries, and are skipped
    internal static (int Samples, int Avg, int Min, int Max) Compute(float[] data)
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
}
