using System.Diagnostics;
using System.Globalization;
using System.Text;
using System.Text.Json;
using FloatingLyrics.Core.Matching;

namespace FloatingLyrics.Core.Lyrics.Providers.Kugou;

/// <summary>
/// Anonymous KuGou lyrics provider. Search results are screened with the
/// shared <see cref="SongMatcher"/> (≥55 qualified); a qualified candidate is
/// fetched twice: <c>fmt=krc</c> decodes to the word-timed KRC document, and
/// <c>fmt=lrc</c> provides the line-level baseline. A KRC decode failure keeps
/// the LRC line level instead of dropping lyrics. HTTP failures, empty results
/// and decode errors surface as an empty list / null payload rather than
/// exceptions. No login or API key is required.
/// </summary>
public sealed class KugouLyricsProvider : ILyricsProvider, IDisposable
{
    private const string BaseUrl = "https://lyrics.kugou.com";
    private const string ProviderId = "kugou";
    private const string BrowserUserAgent =
        "Mozilla/5.0 (iPhone; CPU iPhone OS 16_0 like Mac OS X) AppleWebKit/605.1.15";
    private const string Referer = "https://www.kugou.com/";
    private const char TrackKeySeparator = '|';

    private readonly HttpClient _http;
    private readonly LyricCacheStore? _lyricCache;
    private bool _disposed;

    public KugouLyricsProvider(LyricCacheStore? lyricCache = null, HttpMessageHandler? handler = null)
    {
        _lyricCache = lyricCache;
        _http = handler is null ? new HttpClient() : new HttpClient(handler);
    }

    public string Id => ProviderId;

    public string DisplayName => "酷狗音乐";

    public LyricsCapabilities Capabilities =>
        LyricsCapabilities.LineTimed | LyricsCapabilities.WordTimed;

    public async Task<IReadOnlyList<LyricsTrackCandidate>> SearchAsync(
        NowPlayingSong song,
        CancellationToken cancellationToken)
    {
        try
        {
            var keyword = $"{song.Title} {song.Artist}".Trim();
            var query = $"/search?ver=1&man=yes&client=pc"
                + $"&keyword={Uri.EscapeDataString(keyword)}&duration=0&hash=0";

            using var request = new HttpRequestMessage(HttpMethod.Get, new Uri(new Uri(BaseUrl), query));
            AddHeaders(request);

            using var response = await _http.SendAsync(request, cancellationToken).ConfigureAwait(false);
            if (!response.IsSuccessStatusCode)
            {
                return [];
            }

            var body = await response.Content.ReadAsStringAsync(cancellationToken).ConfigureAwait(false);
            using var document = JsonDocument.Parse(body);
            if (document.RootElement.ValueKind != JsonValueKind.Object
                || !document.RootElement.TryGetProperty("candidates", out var candidates)
                || candidates.ValueKind != JsonValueKind.Array)
            {
                return [];
            }

            var songs = new List<SongCandidate>();
            var trackKeys = new Dictionary<long, string>();
            foreach (var item in candidates.EnumerateArray())
            {
                if (item.ValueKind != JsonValueKind.Object
                    || !item.TryGetProperty("id", out var idNode)
                    || idNode.ValueKind != JsonValueKind.String)
                {
                    continue;
                }

                var id = idNode.GetString() ?? string.Empty;
                var accessKey = ReadString(item, "accesskey");
                if (id.Length == 0 || accessKey.Length == 0
                    || !long.TryParse(id, NumberStyles.Integer, CultureInfo.InvariantCulture, out var idValue))
                {
                    continue;
                }

                songs.Add(new SongCandidate(
                    idValue,
                    ReadString(item, "song"),
                    ReadString(item, "singer"),
                    ReadDuration(item)));
                trackKeys[idValue] = $"{id}{TrackKeySeparator}{accessKey}";
            }

            var match = SongMatcher.Match(song, songs);
            if (match is null)
            {
                return [];
            }

            return [new LyricsTrackCandidate(
                trackKeys[match.Id],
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
            Trace.TraceWarning($"Kugou search failed: {ex.GetType().Name}: {ex.Message}");
            return [];
        }
    }

    public async Task<LyricPayload?> FetchAsync(
        LyricsTrackCandidate track,
        CancellationToken cancellationToken)
    {
        var separator = track.TrackKey.IndexOf(TrackKeySeparator);
        if (separator <= 0 || separator == track.TrackKey.Length - 1)
        {
            return null;
        }

        var id = track.TrackKey[..separator];
        var accessKey = track.TrackKey[(separator + 1)..];

        var cached = _lyricCache?.TryGet(ProviderId, track.TrackKey);
        if (cached is not null)
        {
            return cached;
        }

        try
        {
            var krc = await DownloadKrcAsync(id, accessKey, cancellationToken).ConfigureAwait(false);
            var lrc = await DownloadPlainLrcAsync(id, accessKey, cancellationToken).ConfigureAwait(false);

            if (string.IsNullOrWhiteSpace(lrc) && string.IsNullOrWhiteSpace(krc))
            {
                return null;
            }

            var payload = new LyricPayload(lrc, null, krc, WordFormat.Krc);
            _lyricCache?.Put(ProviderId, track.TrackKey, payload);
            return payload;
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception ex)
        {
            Trace.TraceWarning($"Kugou fetch failed: {ex.GetType().Name}: {ex.Message}");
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

    private async Task<string?> DownloadKrcAsync(string id, string accessKey, CancellationToken cancellationToken)
    {
        var content = await DownloadEnvelopeContentAsync(id, accessKey, "krc", cancellationToken).ConfigureAwait(false);
        return KrcCodec.Decrypt(content);
    }

    private async Task<string?> DownloadPlainLrcAsync(string id, string accessKey, CancellationToken cancellationToken)
    {
        var content = await DownloadEnvelopeContentAsync(id, accessKey, "lrc", cancellationToken).ConfigureAwait(false);
        if (string.IsNullOrWhiteSpace(content))
        {
            return null;
        }

        try
        {
            var text = Encoding.UTF8.GetString(Convert.FromBase64String(content));
            if (text.Length > 0 && text[0] == '\uFEFF')
            {
                text = text[1..];
            }

            return string.IsNullOrWhiteSpace(text) ? null : text;
        }
        catch (FormatException)
        {
            return null;
        }
    }

    private async Task<string?> DownloadEnvelopeContentAsync(
        string id,
        string accessKey,
        string format,
        CancellationToken cancellationToken)
    {
        var query = $"/download?ver=1&client=pc"
            + $"&id={Uri.EscapeDataString(id)}"
            + $"&accesskey={Uri.EscapeDataString(accessKey)}"
            + $"&fmt={format}&charset=utf8";

        using var request = new HttpRequestMessage(HttpMethod.Get, new Uri(new Uri(BaseUrl), query));
        AddHeaders(request);

        using var response = await _http.SendAsync(request, cancellationToken).ConfigureAwait(false);
        if (!response.IsSuccessStatusCode)
        {
            return null;
        }

        var body = await response.Content.ReadAsStringAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            using var document = JsonDocument.Parse(body);
            return document.RootElement.ValueKind == JsonValueKind.Object
                ? ReadString(document.RootElement, "content")
                : null;
        }
        catch (JsonException)
        {
            return null;
        }
    }

    private static TimeSpan ReadDuration(JsonElement item)
    {
        if (item.TryGetProperty("duration", out var value)
            && value.ValueKind == JsonValueKind.Number
            && value.TryGetDouble(out var milliseconds)
            && milliseconds >= 0)
        {
            return TimeSpan.FromMilliseconds(Math.Min(milliseconds, long.MaxValue / TimeSpan.TicksPerMillisecond));
        }

        return TimeSpan.Zero;
    }

    private static string ReadString(JsonElement element, string propertyName) =>
        element.TryGetProperty(propertyName, out var value) && value.ValueKind == JsonValueKind.String
            ? value.GetString() ?? string.Empty
            : string.Empty;

    private static void AddHeaders(HttpRequestMessage request)
    {
        request.Headers.TryAddWithoutValidation("User-Agent", BrowserUserAgent);
        request.Headers.TryAddWithoutValidation("Referer", Referer);
    }
}
