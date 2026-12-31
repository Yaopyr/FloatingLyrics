using FloatingLyrics.App.Infrastructure.NeteaseMemory;
using FloatingLyrics.Core.Playback;

namespace FloatingLyrics.App.Playback;

public readonly record struct PlaybackCapabilities(
    bool CanSkipPrevious,
    bool CanTogglePlayPause,
    bool CanSkipNext);

public sealed record PlaybackSample(
    string Title,
    string Artist,
    TimeSpan Duration,
    TimeSpan Position,
    bool IsPlaying,
    DateTimeOffset SampledAt,
    string SourceId,
    PlaybackCapabilities Capabilities,
    ClockSource Source = ClockSource.SmtcTimeline,
    string Fingerprint = "",
    byte[]? CoverBytes = null,
    MemoryClockDiagnostics? MemoryDiagnostics = null,
    TimeSpan SmtcPosition = default,
    TimeSpan SmtcDuration = default,
    DateTimeOffset? SmtcLastUpdated = null);

