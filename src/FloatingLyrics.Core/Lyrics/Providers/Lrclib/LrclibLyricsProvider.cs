using System.Diagnostics;
using System.Globalization;
using System.Text.Json;
using FloatingLyrics.Core.Matching;

namespace FloatingLyrics.Core.Lyrics.Providers.Lrclib;

/// <summary>
/// Anonymous LRCLIB lyrics provider. It only serves line-timed lyrics: the
/// <c>syncedLyrics</c> field is returned as LRC; the weak word-level
/// <c>lyricsfile</c>/<c>hasWordSync</c> fields are never treated as word-timed.
/// Search results are screened with the shared <see cref="SongMatcher"/>; HTTP
/// failures and empty results surface as an empty list / null payload rather
/// than exceptions.
/// </summary>
public sealed class LrclibLyricsProvider : ILyricsProvider, IDisposable
{
    private const string BaseUrl = "https://lrclib.net";
    private const string SearchPath = "/api/search";
    private const string GetPath = "/api/get/{0}";
    private const string UserAgent = "FloatingLyrics/2.3.2 (https://github.com/Yaopyr/FloatingLyrics)";

    private readonly HttpClient _http;
    private readonly LyricCacheStore? _lyricCache;
    private bool _disposed;

    public LrclibLyricsProvider(LyricCacheStore? lyricCache = null, HttpMessageHandler? handler = null)
    {
        _lyricCache = lyricCache;
        _http = handler is null ? new HttpClient() : new HttpClient(handler);
    }

    public string Id => LyricsProviderIds.Lrclib;

    public string DisplayName => "LRCLIB";

    public LyricsCapabilities Capabilities => LyricsCapabilities.LineTimed;

    public async Task<IReadOnlyList<LyricsTrackCandidate>> SearchAsync(
        NowPlayingSong song,
        CancellationToken cancellationToken)
    {
        try
        {
            var query = $"{SearchPath}?track_name={Uri.EscapeDataString(song.Title)}"
                + $"&artist_name={Uri.EscapeDataString(song.Artist)}";
            using var request = new HttpRequestMessage(HttpMethod.Get, new Uri(new Uri(BaseUrl), query));
            request.Headers.TryAddWithoutValidation("User-Agent", UserAgent);

            using var response = await _http.SendAsync(request, cancellationToken).ConfigureAwait(false);
            if (!response.IsSuccessStatusCode)
            {
                return [];
            }

            var body = await response.Content.ReadAsStringAsync(cancellationToken).ConfigureAwait(false);
            using var document = JsonDocument.Parse(body);
            if (document.RootElement.ValueKind != JsonValueKind.Array)
            {
                return [];
            }

            var candidates = new List<SongCandidate>();
            foreach (var item in document.RootElement.EnumerateArray())
            {
                if (item.ValueKind != JsonValueKind.Object
                    || !item.TryGetProperty("id", out var idElement)
                    || idElement.ValueKind != JsonValueKind.Number)
                {
                    continue;
                }

                candidates.Add(new SongCandidate(
                    idElement.GetInt64(),
                    ReadString(item, "trackName"),
                    ReadString(item, "artistName"),
                    ReadDuration(item)));
            }

            var match = SongMatcher.Match(song, candidates);
            return match is null
                ? []
                : [new LyricsTrackCandidate(
                    match.Id.ToString(CultureInfo.InvariantCulture),
                    match.Title,
                    match.Artist,
                    match.Duration)];
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception ex)
        {
            Trace.TraceWarning($"LRCLIB search failed: {ex.GetType().Name}: {ex.Message}");
            return [];
        }
    }

    public async Task<LyricPayload?> FetchAsync(
        LyricsTrackCandidate track,
        CancellationToken cancellationToken)
    {
        if (!long.TryParse(
                track.TrackKey,
                NumberStyles.Integer,
                CultureInfo.InvariantCulture,
                out var id))
        {
            return null;
        }

        var cached = _lyricCache?.TryGet(Id, track.TrackKey);
        if (cached is not null)
        {
            return cached;
        }

        try
        {
            var path = string.Format(CultureInfo.InvariantCulture, GetPath, id);
            using var request = new HttpRequestMessage(HttpMethod.Get, new Uri(new Uri(BaseUrl), path));
            request.Headers.TryAddWithoutValidation("User-Agent", UserAgent);

            using var response = await _http.SendAsync(request, cancellationToken).ConfigureAwait(false);
            if (!response.IsSuccessStatusCode)
            {
                return null;
            }

            var body = await response.Content.ReadAsStringAsync(cancellationToken).ConfigureAwait(false);
            using var document = JsonDocument.Parse(body);
            var synced = ReadString(document.RootElement, "syncedLyrics");
            if (string.IsNullOrWhiteSpace(synced))
            {
                return null;
            }

            var payload = new LyricPayload(synced, null, null, WordFormat.Yrc);
            _lyricCache?.Put(Id, track.TrackKey, payload);
            return payload;
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception ex)
        {
            Trace.TraceWarning($"LRCLIB fetch failed: {ex.GetType().Name}: {ex.Message}");
            return null;
        }
    }

    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        _http.Dispose();
    }

    private static TimeSpan ReadDuration(JsonElement item)
    {
        if (item.TryGetProperty("duration", out var value)
            && value.ValueKind == JsonValueKind.Number
            && value.TryGetDouble(out var seconds)
            && seconds >= 0)
        {
            return TimeSpan.FromSeconds(seconds);
        }

        return TimeSpan.Zero;
    }

    private static string ReadString(JsonElement element, string propertyName) =>
        element.TryGetProperty(propertyName, out var value) && value.ValueKind == JsonValueKind.String
            ? value.GetString() ?? string.Empty
            : string.Empty;
}
