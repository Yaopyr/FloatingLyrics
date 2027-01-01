using System.Diagnostics;
using System.Globalization;
using FloatingLyrics.Core.Lyrics;
using FloatingLyrics.Core.Matching;

namespace FloatingLyrics.Core.Lyrics.Providers.Netease;

/// <summary>
/// NetEase Cloud Music lyrics provider. Search results are scored with the
/// shared <see cref="SongMatcher"/>; the song-id match cache stays private to
/// this provider and is never exposed to the common layer.
/// </summary>
public sealed class NeteaseLyricsProvider : ILyricsProvider, IDisposable
{
    private readonly NeteaseClient _client;
    private readonly SongMatchCacheStore _matches;

    public NeteaseLyricsProvider(
        LyricCacheStore? lyricCache = null,
        string? matchCachePath = null,
        HttpMessageHandler? handler = null)
    {
        _client = new NeteaseClient(handler, lyricCache: lyricCache);
        _matches = matchCachePath is null
            ? new SongMatchCacheStore(Path.Combine(Path.GetTempPath(), "floatinglyrics-netease-matches.json"))
            : new SongMatchCacheStore(matchCachePath);
    }

    public string Id => LyricsProviderIds.Netease;

    public string DisplayName => "网易云音乐";

    public LyricsCapabilities Capabilities =>
        LyricsCapabilities.LineTimed | LyricsCapabilities.WordTimed;

    public async Task<IReadOnlyList<LyricsTrackCandidate>> SearchAsync(
        NowPlayingSong song,
        CancellationToken cancellationToken)
    {
        var cachedSongId = _matches.TryGet(song.Title, song.Artist, song.Duration);
        if (cachedSongId is { } songId)
        {
            return [new LyricsTrackCandidate(
                songId.ToString(CultureInfo.InvariantCulture),
                song.Title,
                song.Artist,
                song.Duration)];
        }

        var query = $"{song.Title} {song.Artist}".Trim();
        var songs = await _client.SearchAsync(query, cancellationToken).ConfigureAwait(false);
        var match = SongMatcher.Match(song, songs);
        if (match is null)
        {
            Trace.TraceWarning($"Netease match found no candidate for '{song.Title}' - '{song.Artist}'.");
            return [];
        }

        _matches.Put(song.Title, song.Artist, song.Duration, match.Id);
        return [new LyricsTrackCandidate(
            match.Id.ToString(CultureInfo.InvariantCulture),
            match.Title,
            match.Artist,
            match.Duration)];
    }

    public async Task<LyricPayload?> FetchAsync(
        LyricsTrackCandidate track,
        CancellationToken cancellationToken)
    {
        if (!long.TryParse(
                track.TrackKey,
                NumberStyles.Integer,
                CultureInfo.InvariantCulture,
                out var songId))
        {
            return null;
        }

        return await _client.GetLyricsAsync(songId, cancellationToken).ConfigureAwait(false);
    }

    public void InvalidateCachedMatch(NowPlayingSong song) =>
        _matches.Remove(song.Title, song.Artist, song.Duration);

    public void Dispose() => _client.Dispose();
}
