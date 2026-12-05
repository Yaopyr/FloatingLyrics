using System.Diagnostics;

namespace FloatingLyrics.App.Overlay.Rendering;

/// <summary>
/// Rolling 60-second window of composition durations. UI-thread only; the
/// reclaim guardrail compares a window taken before a reclaim with the window
/// observed 60 seconds after it.
/// </summary>
internal sealed class FrameTimingRecorder
{
    private static readonly long WindowTicks = Stopwatch.Frequency * 60;

    private readonly Queue<(long TimestampTicks, double Milliseconds)> _samples = new();

    public void Add(double milliseconds, long timestampTicks)
    {
        _samples.Enqueue((timestampTicks, milliseconds));
        Prune(timestampTicks);
    }

    public FrameTiming Snapshot(long nowTicks)
    {
        Prune(nowTicks);
        if (_samples.Count == 0)
        {
            return default;
        }

        var total = 0.0;
        var max = 0.0;
        foreach (var (_, milliseconds) in _samples)
        {
            total += milliseconds;
            max = Math.Max(max, milliseconds);
        }

        return new FrameTiming(total / _samples.Count, max, _samples.Count);
    }

    private void Prune(long nowTicks)
    {
        while (_samples.Count > 0 && nowTicks - _samples.Peek().TimestampTicks > WindowTicks)
        {
            _samples.Dequeue();
        }
    }
}

/// <summary>Frame-duration statistics for a window; <c>Count == 0</c> means empty.</summary>
internal readonly record struct FrameTiming(double AverageMs, double MaxMs, int Count);
