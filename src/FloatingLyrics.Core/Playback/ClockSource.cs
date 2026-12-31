namespace FloatingLyrics.Core.Playback;

/// <summary>
/// The timing basis a playback sample is driven by.
/// </summary>
public enum ClockSource
{
    /// <summary>
    /// NetEase memory clock: a fresh memory snapshot is the authoritative
    /// reading for the NetEase session (ADR-0001, ADR-0003).
    /// </summary>
    NetEaseMemory,

    /// <summary>
    /// SMTC timeline: the session publishes a usable duration and position.
    /// </summary>
    SmtcTimeline,

    /// <summary>
    /// No progress: no usable reading exists. The clock freezes in safe
    /// no-progress mode: no tick advance, no extrapolation, no seek detection.
    /// </summary>
    NoProgress,

    /// <summary>
    /// Free-run fallback: a non-NetEase session whose SMTC timeline is missing
    /// keeps advancing by wall clock. It is a fallback behavior, not a clock
    /// source, and never applies to NetEase sessions.
    /// </summary>
    FreeRun,
}
