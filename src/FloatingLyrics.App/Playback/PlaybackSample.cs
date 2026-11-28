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
    byte[]? CoverBytes = null);
