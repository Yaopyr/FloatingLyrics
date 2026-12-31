using FloatingLyrics.Core.Netease.MemoryClock;

namespace FloatingLyrics.Core.Playback;

/// <summary>
/// Pure arbitration over playback readings. Combines the latest SMTC timeline
/// capture with the latest NetEase memory-clock snapshot (ADR-0003): a fresh
/// memory snapshot wins; both valid pick the newer as-of (tie goes to memory);
/// a stale or absent reading falls back to the SMTC timeline, then to safe
/// no-progress (NetEase) or free-run (other players).
/// </summary>
public static class PlaybackArbiter
{
    /// <summary>
    /// Picks the clock source for a session from its SMTC reading: a usable
    /// duration selects the SMTC timeline; a missing timeline is safe
    /// no-progress for a NetEase session and wall-clock free-run otherwise.
    /// </summary>
    public static ClockSource Decide(bool isNetease, TimeSpan duration)
    {
        if (duration > TimeSpan.Zero)
        {
            return ClockSource.SmtcTimeline;
        }

        return isNetease ? ClockSource.NoProgress : ClockSource.FreeRun;
    }

    /// <summary>
    /// Non-seekable invariant: a NetEase session never exposes a seek or
    /// progress-drag capability (CanSeek=false by invariant); the progress
    /// line stays read-only. Non-NetEase sessions do not carry this restriction.
    /// </summary>
    public static bool IsNonSeekable(bool isNetease) => isNetease;

    /// <summary>
    /// Arbitrates the combined SMTC and memory readings into one verdict.
    /// </summary>
    public static PlaybackVerdict Arbitrate(PlaybackInputs inputs)
    {
        var memory = inputs.Memory;
        var memoryFresh = inputs.IsNetease && memory is not null && IsFresh(memory, inputs.Now);
        var smtcHasDuration = inputs.SmtcDuration > TimeSpan.Zero;

        if (memoryFresh && memory is { } mem)
        {
            // Both valid: the newer as-of wins; a tie (or a missing SMTC
            // timestamp) goes to the memory snapshot.
            var smtcWins = smtcHasDuration
                && inputs.SmtcLastUpdated != default
                && inputs.SmtcLastUpdated > mem.SampledAt;

            if (smtcWins)
            {
                return new PlaybackVerdict(
                    ClockSource.SmtcTimeline,
                    inputs.SmtcPosition,
                    inputs.SmtcDuration,
                    inputs.SmtcIsPlaying,
                    inputs.SmtcLastUpdated);
            }

            return new PlaybackVerdict(
                ClockSource.NetEaseMemory,
                TimeSpan.FromSeconds(mem.PositionSeconds),
                TimeSpan.FromSeconds(mem.DurationSeconds),
                ResolveMemoryIsPlaying(mem.Status, inputs.SmtcIsPlaying),
                mem.SampledAt);
        }

        var source = Decide(inputs.IsNetease, inputs.SmtcDuration);
        return new PlaybackVerdict(
            source,
            inputs.SmtcPosition,
            inputs.SmtcDuration,
            inputs.SmtcIsPlaying,
            inputs.SmtcLastUpdated);
    }

    private static bool IsFresh(MemoryClockSnapshot memory, DateTimeOffset now)
    {
        var age = now - memory.SampledAt;
        if (age < TimeSpan.Zero)
        {
            age = TimeSpan.Zero;
        }

        return age <= MemoryClockCadence.FreshnessLimitForStatus(memory.Status);
    }

    // Memory status 1 (playing) / 2 (paused) is authoritative; any other raw
    // status falls back to the SMTC play state.
    private static bool ResolveMemoryIsPlaying(int status, bool smtcIsPlaying) =>
        status is 1 or 2 ? status == 1 : smtcIsPlaying;
}
