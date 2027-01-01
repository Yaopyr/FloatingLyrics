using System.Diagnostics;
using System.Globalization;
using System.Net;
using System.Text.Json;
using FloatingLyrics.Core.Lyrics;
using FloatingLyrics.Core.Matching;

namespace FloatingLyrics.Core.Lyrics.Providers.Netease;

/// <summary>
/// Anonymous NetEase web API client: song search and lyric fetch. This type is
/// internal to the NetEase provider; the common layer and the engine only see
/// <see cref="NeteaseLyricsProvider"/>.
/// </summary>
public sealed class NeteaseClient : IDisposable
{
    private const string BaseUrl = "https://music.163.com";
    private const string CloudSearchPath = "/weapi/cloudsearch/get/web";
    private const string PublicSearchPath = "/api/search/get/web";
    private const string LegacyLyricPath = "/api/song/lyric";
    private const string V1LyricPath = "/api/song/lyric/v1";
    private const string ProviderId = "netease";
    private const int MaxAttempts = 3;
    private const string BrowserUserAgent =
        "Mozilla/5.0 (Windows NT 10.0; Win64; x64) AppleWebKit/537.36 (KHTML, like Gecko) Chrome/131.0.0.0 Safari/537.36";

    private static readonly Uri BaseUri = new(BaseUrl);

    private readonly TimeSpan _retryDelay;
    private readonly LyricCacheStore? _lyricCache;
    private readonly CookieContainer _cookieContainer = new();
    private readonly HttpClient _http;
    private bool _disposed;

    public NeteaseClient(
        HttpMessageHandler? handler = null,
        TimeSpan? retryDelay = null,
        LyricCacheStore? lyricCache = null)
    {
        _retryDelay = retryDelay ?? TimeSpan.FromMilliseconds(300);
        _lyricCache = lyricCache;

        // The cookie container is retained for the anonymous request session;
        // it is never seeded from persisted credentials.
        _http = handler is null
            ? new HttpClient(new HttpClientHandler { CookieContainer = _cookieContainer })
            : new HttpClient(handler);
    }

    public async Task<IReadOnlyList<SongCandidate>> SearchAsync(
        string query,
        CancellationToken cancellationToken)
    {
        if (string.IsNullOrWhiteSpace(query))
        {
            return Array.Empty<SongCandidate>();
        }

        // The public GET endpoint works anonymously on every machine observed so far;
        // weapi cloudsearch is kept as a fallback for when it fails or has no results.
        var songs = await SearchPublicAsync(query, cancellationToken).ConfigureAwait(false);
        if (songs.Count > 0)
        {
            return songs;
        }

        return await SearchCloudSearchAsync(query, cancellationToken).ConfigureAwait(false);
    }

    private async Task<IReadOnlyList<SongCandidate>> SearchPublicAsync(
        string query,
        CancellationToken cancellationToken)
    {
        try
        {
            var path = $"{PublicSearchPath}?s={Uri.EscapeDataString(query)}&type=1&limit=10&offset=0";
            using var document = await GetApiJsonAsync(path, cancellationToken).ConfigureAwait(false);
            if (document is null)
            {
                Trace.TraceWarning("Netease public search request failed after retries.");
                return Array.Empty<SongCandidate>();
            }

            return ParseSongs(document.RootElement);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception ex)
        {
            LogFailure("public search", ex);
            return Array.Empty<SongCandidate>();
        }
    }

    private async Task<IReadOnlyList<SongCandidate>> SearchCloudSearchAsync(
        string query,
        CancellationToken cancellationToken)
    {
        try
        {
            var payload = JsonSerializer.Serialize(new
            {
                s = query,
                type = 1,
                limit = 10,
                offset = 0,
            });

            using var document = await PostWeApiAsync(CloudSearchPath, payload, cancellationToken)
                .ConfigureAwait(false);
            if (document is null)
            {
                Trace.TraceWarning("Netease cloud search request failed after retries.");
                return Array.Empty<SongCandidate>();
            }

            return ParseSongs(document.RootElement);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception ex)
        {
            LogFailure("cloud search", ex);
            return Array.Empty<SongCandidate>();
        }
    }

    public async Task<LyricPayload?> GetLyricsAsync(long songId, CancellationToken cancellationToken)
    {
        var cached = _lyricCache?.TryGet(ProviderId, FormatId(songId));
        if (cached is not null)
        {
            return cached;
        }

        try
        {
            // One v1 request carries lrc, tlyric/ytlrc, yrc and romalrc.
            string? lrc = null;
            string? translation = null;
            string? yrc = null;
            string? romalrc = null;

            using var v1Document = await GetApiJsonAsync(
                $"{V1LyricPath}?id={FormatId(songId)}&yv=-1&tv=-1&lv=-1",
                cancellationToken).ConfigureAwait(false);
            if (v1Document is not null)
            {
                lrc = ReadLyricText(v1Document.RootElement, "lrc");
                var ytlrc = ReadLyricText(v1Document.RootElement, "ytlrc");
                // Word-level translation text arrives as a line-level document;
                // prefer it over the plain tlyric when it carries content.
                translation = !string.IsNullOrWhiteSpace(ytlrc)
                    ? ytlrc
                    : ReadLyricText(v1Document.RootElement, "tlyric");
                yrc = ReadLyricText(v1Document.RootElement, "yrc");
                romalrc = ReadLyricText(v1Document.RootElement, "romalrc");
            }

            // Fall back to the legacy endpoint when v1 failed entirely, returned
            // no usable lyrics, or is line-level only. A word-lyric failure
            // must never drop the line-level LRC.
            if (v1Document is null || IsBlank(yrc))
            {
                using var legacyDocument = await GetApiJsonAsync(
                    $"{LegacyLyricPath}?os=pc&id={FormatId(songId)}&lv=-1&kv=-1&tv=-1",
                    cancellationToken).ConfigureAwait(false);
                if (legacyDocument is not null)
                {
                    lrc ??= ReadLyricText(legacyDocument.RootElement, "lrc");
                    translation ??= ReadLyricText(legacyDocument.RootElement, "tlyric");
                    yrc ??= ReadLyricText(legacyDocument.RootElement, "yrc");
                }
            }

            if (IsBlank(lrc) && IsBlank(yrc))
            {
                return null;
            }

            var result = new LyricPayload(
                NormalizeOptional(lrc),
                NormalizeOptional(translation),
                NormalizeOptional(yrc),
                WordFormat.Yrc,
                NormalizeOptional(romalrc));
            _lyricCache?.Put(ProviderId, FormatId(songId), result);
            return result;
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception ex)
        {
            LogFailure($"lyrics for song {songId}", ex);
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

    private Task<JsonDocument?> PostWeApiAsync(
        string path,
        string jsonPayload,
        CancellationToken cancellationToken) =>
        SendJsonWithRetryAsync(
            () =>
            {
                var (parameters, encSecKey) = WeApiCrypto.Encrypt(jsonPayload);
                var request = new HttpRequestMessage(HttpMethod.Post, new Uri(BaseUri, path))
                {
                    Content = new FormUrlEncodedContent(new Dictionary<string, string>
                    {
                        ["params"] = parameters,
                        ["encSecKey"] = encSecKey,
                    }),
                };
                AddBrowserHeaders(request);
                return request;
            },
            cancellationToken);

    private Task<JsonDocument?> GetApiJsonAsync(string path, CancellationToken cancellationToken) =>
        SendJsonWithRetryAsync(
            () =>
            {
                var request = new HttpRequestMessage(HttpMethod.Get, new Uri(BaseUri, path));
                AddBrowserHeaders(request);
                return request;
            },
            cancellationToken);

    private async Task<JsonDocument?> SendJsonWithRetryAsync(
        Func<HttpRequestMessage> createRequest,
        CancellationToken cancellationToken)
    {
        for (var attempt = 1; attempt <= MaxAttempts; attempt++)
        {
            cancellationToken.ThrowIfCancellationRequested();

            try
            {
                using var request = createRequest();
                using var response = await _http
                    .SendAsync(request, cancellationToken)
                    .ConfigureAwait(false);

                if (!response.IsSuccessStatusCode)
                {
                    if (IsTransientFailure(response.StatusCode) && attempt < MaxAttempts)
                    {
                        await DelayBeforeRetryAsync(cancellationToken).ConfigureAwait(false);
                        continue;
                    }

                    return null;
                }

                var body = await response.Content.ReadAsStringAsync(cancellationToken).ConfigureAwait(false);
                try
                {
                    return JsonDocument.Parse(body);
                }
                catch (JsonException)
                {
                    if (attempt < MaxAttempts)
                    {
                        await DelayBeforeRetryAsync(cancellationToken).ConfigureAwait(false);
                        continue;
                    }

                    return null;
                }
            }
            catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
            {
                throw;
            }
            catch (Exception ex) when (ex is HttpRequestException or IOException or TaskCanceledException)
            {
                if (attempt < MaxAttempts)
                {
                    await DelayBeforeRetryAsync(cancellationToken).ConfigureAwait(false);
                    continue;
                }

                return null;
            }
        }

        return null;
    }

    // Only transient failures are worth another attempt. Permanent client errors
    // (400/401/403/404/405/410/422, etc.) return immediately so a speculative
    // endpoint such as a missing lyric cannot cost three round trips per song.
    private static bool IsTransientFailure(HttpStatusCode statusCode) =>
        statusCode is HttpStatusCode.RequestTimeout or HttpStatusCode.TooManyRequests
        || (int)statusCode is >= 500 and <= 599;

    private static void AddBrowserHeaders(HttpRequestMessage request)
    {
        request.Headers.TryAddWithoutValidation("User-Agent", BrowserUserAgent);
        request.Headers.TryAddWithoutValidation("Referer", BaseUrl + "/");
    }

    private static IReadOnlyList<SongCandidate> ParseSongs(JsonElement root)
    {
        if (root.ValueKind != JsonValueKind.Object
            || !root.TryGetProperty("result", out var result)
            || result.ValueKind != JsonValueKind.Object
            || !result.TryGetProperty("songs", out var songs)
            || songs.ValueKind != JsonValueKind.Array)
        {
            return Array.Empty<SongCandidate>();
        }

        var candidates = new List<SongCandidate>();
        foreach (var song in songs.EnumerateArray())
        {
            if (song.ValueKind != JsonValueKind.Object || !TryGetSongId(song, out var id))
            {
                continue;
            }

            candidates.Add(new SongCandidate(
                id,
                ReadString(song, "name"),
                ReadArtist(song),
                TimeSpan.FromMilliseconds(ReadDurationMilliseconds(song))));
        }

        return candidates;
    }

    private static bool TryGetSongId(JsonElement song, out long id)
    {
        id = 0L;
        if (!song.TryGetProperty("id", out var value))
        {
            return false;
        }

        return value.ValueKind switch
        {
            JsonValueKind.Number => value.TryGetInt64(out id),
            JsonValueKind.String => long.TryParse(
                value.GetString(),
                NumberStyles.Integer,
                CultureInfo.InvariantCulture,
                out id),
            _ => false,
        };
    }

    private static string ReadArtist(JsonElement song)
    {
        foreach (var property in new[] { "ar", "artists" })
        {
            if (!song.TryGetProperty(property, out var artists) || artists.ValueKind != JsonValueKind.Array)
            {
                continue;
            }

            foreach (var artist in artists.EnumerateArray())
            {
                var name = artist.ValueKind == JsonValueKind.Object ? ReadString(artist, "name") : string.Empty;
                if (name.Length > 0)
                {
                    return name;
                }
            }
        }

        return string.Empty;
    }

    private static double ReadDurationMilliseconds(JsonElement song)
    {
        foreach (var property in new[] { "dt", "duration" })
        {
            if (song.TryGetProperty(property, out var value)
                && value.ValueKind == JsonValueKind.Number
                && value.TryGetDouble(out var milliseconds)
                && milliseconds >= 0)
            {
                return Math.Min(milliseconds, long.MaxValue / TimeSpan.TicksPerMillisecond);
            }
        }

        return 0d;
    }

    private static string ReadString(JsonElement element, string propertyName) =>
        element.TryGetProperty(propertyName, out var value) && value.ValueKind == JsonValueKind.String
            ? value.GetString() ?? string.Empty
            : string.Empty;

    private static string? ReadLyricText(JsonElement root, string section)
    {
        if (root.ValueKind != JsonValueKind.Object
            || !root.TryGetProperty(section, out var node)
            || node.ValueKind != JsonValueKind.Object
            || !node.TryGetProperty("lyric", out var lyric)
            || lyric.ValueKind != JsonValueKind.String)
        {
            return null;
        }

        return lyric.GetString();
    }

    private static bool IsBlank(string? value) => string.IsNullOrWhiteSpace(value);

    private static string? NormalizeOptional(string? value) =>
        string.IsNullOrWhiteSpace(value) ? null : value;

    private static string FormatId(long songId) => songId.ToString(CultureInfo.InvariantCulture);

    private static void LogFailure(string operation, Exception exception) =>
        Trace.TraceWarning($"Netease {operation} failed: {exception.GetType().Name}: {exception.Message}");

    private Task DelayBeforeRetryAsync(CancellationToken cancellationToken) =>
        _retryDelay > TimeSpan.Zero ? Task.Delay(_retryDelay, cancellationToken) : Task.CompletedTask;
}
