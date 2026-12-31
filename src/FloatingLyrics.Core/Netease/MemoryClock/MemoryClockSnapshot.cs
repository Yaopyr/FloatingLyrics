namespace FloatingLyrics.Core.Netease.MemoryClock;

/// <summary>
/// A memory-clock snapshot at one sampling instant: it describes that instant
/// only and does not extrapolate forward. The raw status maps as 1 playing,
/// 2 paused, 0/3/4 other; the song id is diagnostics-only (ADR-0004).
/// </summary>
public sealed record MemoryClockSnapshot(
    double PositionSeconds,
    double DurationSeconds,
    int Status,
    string SongId,
    DateTimeOffset SampledAt)
{
    /// <summary>True when the raw status reports playback (1).</summary>
    public bool IsPlaying => Status == 1;
}

/// <summary>
/// Outcome of one reader attempt: the classification and, on a hit, the snapshot.
/// <see cref="Reason"/> is a compact English diagnostic code marking which step
/// failed (empty on a hit); it never drives matching or arbitration.
/// </summary>
public sealed record MemoryClockReadResult(
    MemoryClockReadOutcome Outcome,
    MemoryClockSnapshot? Snapshot,
    string Reason = "")
{
    public static MemoryClockReadResult Miss(MemoryClockReadOutcome outcome, string reason = "") =>
        new(outcome, null, reason);
}
