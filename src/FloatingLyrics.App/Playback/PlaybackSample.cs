namespace FloatingLyrics.App.Playback;

public sealed record PlaybackSample(
    string Title,
    string Artist,
    TimeSpan Duration,
    TimeSpan Position,
    bool IsPlaying,
    DateTimeOffset SampledAt,
    string SourceId);
