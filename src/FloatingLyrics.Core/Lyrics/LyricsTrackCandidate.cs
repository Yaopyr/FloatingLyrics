namespace FloatingLyrics.Core.Lyrics;

/// <summary>
/// A track candidate returned by a lyrics provider. <see cref="TrackKey"/> is
/// the provider's own opaque identifier; the common layer never interprets it.
/// </summary>
public sealed record LyricsTrackCandidate(
    string TrackKey,
    string Title,
    string Artist,
    TimeSpan Duration);
