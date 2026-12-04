namespace FloatingLyrics.App.Audio;

/// <summary>
/// Debounces capture start/stop. Opening is immediate; closing is delayed so a
/// brief pause or track change does not tear down and rebuild the WASAPI session.
/// </summary>
public sealed class MusicCaptureGate
{
    private readonly long _stopDelayMs;
    private bool _desired;
    private long _stopAtMs = long.MinValue;

    public MusicCaptureGate(TimeSpan stopDelay)
    {
        _stopDelayMs = (long)stopDelay.TotalMilliseconds;
    }

    public void SetDesired(bool desired, long nowMilliseconds)
    {
        if (desired)
        {
            Volatile.Write(ref _stopAtMs, long.MaxValue);
            Volatile.Write(ref _desired, true);
            return;
        }

        var stopAt = nowMilliseconds + _stopDelayMs;
        // Repeated close requests keep the earliest stop point instead of extending it.
        var current = Volatile.Read(ref _stopAtMs);
        Volatile.Write(ref _stopAtMs, Volatile.Read(ref _desired) ? stopAt : Math.Min(current, stopAt));
        Volatile.Write(ref _desired, false);
    }

    public bool IsOpen(long nowMilliseconds) =>
        Volatile.Read(ref _desired) || nowMilliseconds < Volatile.Read(ref _stopAtMs);
}
