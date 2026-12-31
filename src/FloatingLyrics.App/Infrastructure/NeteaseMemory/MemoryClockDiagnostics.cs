namespace FloatingLyrics.App.Infrastructure.NeteaseMemory;

/// <summary>
/// Read-only snapshot of the memory-clock sampler condition consumed by the
/// diagnostics flyout: whether the clock switch is on, the last read
/// classification and the current backoff delay while the sampler waits out a
/// retry tier.
/// </summary>
public sealed record MemoryClockDiagnostics(
    bool Enabled,
    NeteaseMemoryStatus? LastStatus,
    TimeSpan? BackoffDelay)
{
    /// <summary>Neutral snapshot for when the memory clock switch is off.</summary>
    public static MemoryClockDiagnostics Disabled { get; } = new(false, null, null);
}
