namespace FloatingLyrics.Core.Netease.MemoryClock;

/// <summary>
/// Retry backoff ladder for the NetEase memory clock: 5s → 15s → 60s, then
/// held at 60s. A successful read, process restart or switch reopening resets
/// the ladder back to the first tier (glossary: 退避阶梯).
/// </summary>
public sealed class MemoryClockBackoff
{
    private static readonly TimeSpan[] Tiers =
    {
        TimeSpan.FromSeconds(5),
        TimeSpan.FromSeconds(15),
        TimeSpan.FromSeconds(60),
    };

    private int _tier;

    /// <summary>Current retry delay; the first failure waits the 5s tier.</summary>
    public TimeSpan CurrentDelay => Tiers[_tier];

    /// <summary>Zero-based index of the current tier, for diagnostics.</summary>
    public int TierIndex => _tier;

    /// <summary>Records another failure and advances one tier, holding at 60s.</summary>
    public void RecordFailure()
    {
        if (_tier < Tiers.Length - 1)
        {
            _tier++;
        }
    }

    /// <summary>Resets the ladder after a successful read.</summary>
    public void RecordSuccess() => _tier = 0;

    /// <summary>Resets the ladder on process restart or switch reopening.</summary>
    public void Reset() => _tier = 0;
}
