namespace FloatingLyrics.Core.Netease.MemoryClock;

/// <summary>
/// Sampling cadence tiers for the memory clock (ADR-0003): 233ms while
/// playing, 1.5s while paused, 2s while idle.
/// </summary>
public static class MemoryClockCadence
{
    public static readonly TimeSpan Playing = TimeSpan.FromMilliseconds(233);

    public static readonly TimeSpan Paused = TimeSpan.FromSeconds(1.5);

    public static readonly TimeSpan Idle = TimeSpan.FromSeconds(2);

    /// <summary>Selects the cadence for a raw playback status (1 playing, 2 paused, other idle).</summary>
    public static TimeSpan ForStatus(int status) => status switch
    {
        1 => Playing,
        2 => Paused,
        _ => Idle,
    };
}
