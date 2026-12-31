using FloatingLyrics.Core.Netease.MemoryClock;

namespace FloatingLyrics.Core.Playback;

/// <summary>
/// Combined readings handed to <see cref="PlaybackArbiter"/>: the latest SMTC
/// timeline capture and the latest NetEase memory-clock snapshot (null when no
/// memory reading exists). Pure input record; no platform access here.
/// </summary>
public sealed record PlaybackInputs(
    bool IsNetease,
    TimeSpan SmtcDuration,
    TimeSpan SmtcPosition,
    bool SmtcIsPlaying,
    DateTimeOffset SmtcLastUpdated,
    MemoryClockSnapshot? Memory,
    DateTimeOffset Now);

/// <summary>
/// The arbitration result: the clock source the sample is driven by, the
/// position/duration/play state the views should use, and the instant the
/// winning reading is as-of.
/// </summary>
public sealed record PlaybackVerdict(
    ClockSource Source,
    TimeSpan Position,
    TimeSpan Duration,
    bool IsPlaying,
    DateTimeOffset AsOf);
