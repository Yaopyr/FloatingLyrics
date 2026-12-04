namespace FloatingLyrics.App.Audio;

/// <summary>
/// Tracks whether music has been audible recently. The overlay treats audio as
/// unavailable once no audible packet has arrived for the fallback delay, which
/// hides the reactive effect during pauses instead of pinning it to silence.
/// </summary>
public sealed class MusicAvailabilityTracker
{
    private readonly long _fallbackDelayMs;
    private long _lastAudibleMs = long.MinValue;

    public MusicAvailabilityTracker(TimeSpan fallbackDelay)
    {
        _fallbackDelayMs = (long)fallbackDelay.TotalMilliseconds;
    }

    public void ReportAudible(long nowMilliseconds) =>
        Volatile.Write(ref _lastAudibleMs, nowMilliseconds);

    public bool IsAvailable(long nowMilliseconds)
    {
        var last = Volatile.Read(ref _lastAudibleMs);
        if (last == long.MinValue)
        {
            return false;
        }

        var elapsed = nowMilliseconds - last;
        // A negative elapsed means the clock moved backwards; treat it as expired.
        return elapsed >= 0 && elapsed < _fallbackDelayMs;
    }

    public void Reset() => Volatile.Write(ref _lastAudibleMs, long.MinValue);
}
