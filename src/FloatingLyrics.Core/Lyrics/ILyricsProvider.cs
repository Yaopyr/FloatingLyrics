using FloatingLyrics.Core.Matching;

namespace FloatingLyrics.Core.Lyrics;

/// <summary>
/// Pluggable lyrics source. Implementations live in their own provider
/// directory under <c>Lyrics/Providers/</c> and depend only on this common
/// contract; the common layer must not reference any concrete provider.
/// </summary>
public interface ILyricsProvider
{
    /// <summary>Stable id, matching the <c>Lyrics.Providers</c> config entry.</summary>
    string Id { get; }

    /// <summary>Localized display name for diagnostics and future settings UI.</summary>
    string DisplayName { get; }

    /// <summary>Highest lyric granularity this provider can serve.</summary>
    LyricsCapabilities Capabilities { get; }

    /// <summary>
    /// Searches the provider for tracks matching the now-playing song.
    /// Implementations return an empty list instead of throwing when the
    /// provider has no usable result; candidates are already scored against
    /// the now-playing song by the provider's own matching rules.
    /// </summary>
    Task<IReadOnlyList<LyricsTrackCandidate>> SearchAsync(
        NowPlayingSong song,
        CancellationToken cancellationToken);

    /// <summary>
    /// Fetches the lyric payload for a candidate previously returned by
    /// <see cref="SearchAsync"/>. Returns null when the provider has no lyrics
    /// for the track; failures are reported as null rather than exceptions.
    /// </summary>
    Task<LyricPayload?> FetchAsync(
        LyricsTrackCandidate track,
        CancellationToken cancellationToken);

    /// <summary>
    /// Removes any cached match for the song (e.g. after a manual rematch).
    /// Providers that do not cache matches keep the default no-op.
    /// </summary>
    void InvalidateCachedMatch(NowPlayingSong song)
    {
    }
}
