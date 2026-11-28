namespace FloatingLyrics.Core.Playback;

public sealed record PlaybackSnapshot(
    TimeSpan Position,
    TimeSpan Duration,
    bool IsPlaying,
    DateTimeOffset SampledAt);
