using System.Collections.Concurrent;
using System.Diagnostics;
using System.Globalization;
using System.Net;
using System.Text.Json;
using FloatingLyrics.Core.Matching;

namespace FloatingLyrics.Core.Netease;

public sealed class NeteaseClient : IDisposable
{
    private const string BaseUrl = "https://music.163.com";
    private const string UnikeyPath = "/weapi/login/qrcode/unikey";
    private const string ClientLoginPath = "/weapi/login/qrcode/client/login";
    private const string CloudSearchPath = "/weapi/cloudsearch/get/web";
    private const string PublicSearchPath = "/api/search/get/web";
    private const string LyricPath = "/api/song/lyric";
    private const string YrcEndpoint = "/api/song/lyric/v1";
    private const int MaxAttempts = 3;
    private const string BrowserUserAgent =
        "Mozilla/5.0 (Windows NT 10.0; Win64; x64) AppleWebKit/537.36 (KHTML, like Gecko) Chrome/131.0.0.0 Safari/537.36";

    private static readonly Uri BaseUri = new(BaseUrl);

    private static readonly HashSet<string> CookieAttributes = new(StringComparer.OrdinalIgnoreCase)
    {
        "Max-Age",
        "Expires",
        "Path",
        "Domain",
        "Secure",
        "HttpOnly",
        "SameSite",
        "Version",
        "Comment",
    };

    private readonly ICredentialStore _store;
    private readonly TimeSpan _retryDelay;
    private readonly LyricCacheStore? _lyricCache;
    private readonly ConcurrentDictionary<string, string> _cookies = new(StringComparer.Ordinal);
    private readonly CookieContainer _cookieContainer = new();
    private readonly HttpClient _http;
    private readonly bool _usesCookieContainer;
    private bool _disposed;

    public NeteaseClient(
        ICredentialStore store,
        HttpMessageHandler? handler = null,
        TimeSpan? retryDelay = null,
        LyricCacheStore? lyricCache = null)
    {
        _store = store ?? throw new ArgumentNullException(nameof(store));
        _retryDelay = retryDelay ?? TimeSpan.FromMilliseconds(300);
        _lyricCache = lyricCache;
        _usesCookieContainer = handler is null;

        _http = handler is null
            ? new HttpClient(new HttpClientHandler { CookieContainer = _cookieContainer })
            : new HttpClient(handler);

        SeedCookies(_store.Load());
    }

    public bool IsLoggedIn =>
        _cookies.TryGetValue("MUSIC_U", out var musicU) && !string.IsNullOrEmpty(musicU);

    public async Task<QrLoginSession?> CreateQrLoginAsync(CancellationToken cancellationToken)
    {
        using var document = await PostWeApiAsync(UnikeyPath, """{"type":1}""", cancellationToken).ConfigureAwait(false);
        if (document is null)
        {
            return null;
        }

        if (!document.RootElement.TryGetProperty("unikey", out var unikeyElement)
            || unikeyElement.ValueKind != JsonValueKind.String)
        {
            return null;
        }

        var key = unikeyElement.GetString();
        if (string.IsNullOrEmpty(key))
        {
            return null;
        }

        return new QrLoginSession(key, $"{BaseUrl}/login?codekey={key}");
    }

    public async Task<QrLoginStatus> PollQrLoginAsync(QrLoginSession session, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(session);

        var payload = JsonSerializer.Serialize(new { key = session.Key, type = 1 });
        using var document = await PostWeApiAsync(ClientLoginPath, payload, cancellationToken).ConfigureAwait(false);
        if (document is null)
        {
            return new QrLoginStatus(QrLoginState.Failed, "网络异常，请检查网络连接");
        }

        var root = document.RootElement;
        var message = GetMessage(root);
        var code = root.TryGetProperty("code", out var codeElement)
            && codeElement.TryGetInt32(out var value)
                ? value
                : -1;

        switch (code)
        {
            case 800:
                return new QrLoginStatus(QrLoginState.Expired, message ?? "二维码已过期，请重新获取");
            case 801:
                return new QrLoginStatus(QrLoginState.Waiting, message ?? "等待扫码");
            case 802:
                return new QrLoginStatus(QrLoginState.Scanned, message ?? "已扫码，请在手机上确认");
            case 803:
            {
                // The raw music.163.com endpoint sets cookies via Set-Cookie; the
                // NeteaseCloudMusicApi wrapper additionally mirrors them into a
                // "cookie" body field. Accept both shapes.
                var changed = MergeResponseCookies(root);
                changed |= MergeContainerCookies();

                var persistenceFailed = false;
                if (changed)
                {
                    try
                    {
                        _store.Save(new Dictionary<string, string>(_cookies));
                    }
                    catch (Exception)
                    {
                        // Credential persistence is best effort: a DPAPI or disk
                        // failure must not escape the Task<QrLoginStatus> contract.
                        persistenceFailed = true;
                    }
                }

                if (IsLoggedIn)
                {
                    return new QrLoginStatus(
                        QrLoginState.Confirmed,
                        persistenceFailed ? "登录成功，但登录凭据保存失败，重启后需要重新登录" : message);
                }

                return new QrLoginStatus(
                    QrLoginState.Failed,
                    persistenceFailed ? "登录失败：无法保存登录凭据" : message ?? "登录失败，请重试");
            }

            default:
                return new QrLoginStatus(QrLoginState.Failed, message ?? "登录失败，请重试");
        }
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
        var cached = _lyricCache?.TryGet(songId);
        if (cached is not null)
        {
            return cached;
        }

        try
        {
            var lyricPath = $"{LyricPath}?os=pc&id={FormatId(songId)}&lv=-1&kv=-1&tv=-1";
            using var lyricDocument = await GetApiJsonAsync(lyricPath, cancellationToken).ConfigureAwait(false);
            if (lyricDocument is null)
            {
                Trace.TraceWarning($"Netease lyric request for song {songId} failed after retries.");
                return null;
            }

            var lrc = ReadLyricText(lyricDocument.RootElement, "lrc");
            var translation = ReadLyricText(lyricDocument.RootElement, "tlyric");
            var yrc = ReadLyricText(lyricDocument.RootElement, "yrc");

            // Candidate word-by-word endpoint; the diagnostics probe verifies the live path.
            // Keep it in one constant so a live correction is a one-line change.
            // A YRC failure must not lose the LRC.
            var yrcPath = $"{YrcEndpoint}?id={FormatId(songId)}&yv=-1";
            using var yrcDocument = await GetApiJsonAsync(yrcPath, cancellationToken).ConfigureAwait(false);
            if (yrcDocument is not null)
            {
                var candidate = ReadLyricText(yrcDocument.RootElement, "yrc");
                if (!string.IsNullOrWhiteSpace(candidate))
                {
                    yrc = candidate;
                }
            }

            if (string.IsNullOrWhiteSpace(lrc) && string.IsNullOrWhiteSpace(yrc))
            {
                return null;
            }

            var result = new LyricPayload(
                NormalizeOptional(lrc),
                NormalizeOptional(translation),
                NormalizeOptional(yrc));
            _lyricCache?.Put(songId, result);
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

    public Task LogoutAsync()
    {
        _cookies.Clear();
        if (_usesCookieContainer)
        {
            foreach (Cookie cookie in _cookieContainer.GetCookies(BaseUri))
            {
                cookie.Expired = true;
            }
        }

        _store.Clear();
        return Task.CompletedTask;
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
    // endpoint such as the YRC candidate cannot cost three round trips per song.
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

    private static string? NormalizeOptional(string? value) =>
        string.IsNullOrWhiteSpace(value) ? null : value;

    private static string FormatId(long songId) => songId.ToString(CultureInfo.InvariantCulture);

    private static void LogFailure(string operation, Exception exception) =>
        Trace.TraceWarning($"Netease {operation} failed: {exception.GetType().Name}: {exception.Message}");

    private Task DelayBeforeRetryAsync(CancellationToken cancellationToken) =>
        _retryDelay > TimeSpan.Zero ? Task.Delay(_retryDelay, cancellationToken) : Task.CompletedTask;

    private void SeedCookies(IReadOnlyDictionary<string, string>? saved)
    {
        if (saved is null)
        {
            return;
        }

        foreach (var (name, value) in saved)
        {
            if (string.IsNullOrWhiteSpace(name))
            {
                continue;
            }

            _cookies[name] = value;
            if (_usesCookieContainer)
            {
                TryAddCookie(name, value);
            }
        }
    }

    private bool MergeResponseCookies(JsonElement root)
    {
        if (!root.TryGetProperty("cookie", out var cookieElement)
            || cookieElement.ValueKind != JsonValueKind.String)
        {
            return false;
        }

        return MergeCookies(ParseCookieString(cookieElement.GetString()));
    }

    private bool MergeContainerCookies()
    {
        if (!_usesCookieContainer)
        {
            return false;
        }

        var changed = false;
        foreach (Cookie cookie in _cookieContainer.GetCookies(BaseUri))
        {
            if (string.IsNullOrEmpty(cookie.Name))
            {
                continue;
            }

            if (!_cookies.TryGetValue(cookie.Name, out var existing)
                || !string.Equals(existing, cookie.Value, StringComparison.Ordinal))
            {
                _cookies[cookie.Name] = cookie.Value;
                changed = true;
            }
        }

        return changed;
    }

    private bool MergeCookies(IReadOnlyDictionary<string, string> cookies)
    {
        var changed = false;
        foreach (var (name, value) in cookies)
        {
            if (_cookies.TryGetValue(name, out var existing)
                && string.Equals(existing, value, StringComparison.Ordinal))
            {
                continue;
            }

            _cookies[name] = value;
            changed = true;
            if (_usesCookieContainer)
            {
                TryAddCookie(name, value);
            }
        }

        return changed;
    }

    private void TryAddCookie(string name, string value)
    {
        try
        {
            _cookieContainer.Add(BaseUri, new Cookie(name, value));
        }
        catch (Exception ex) when (ex is CookieException or ArgumentException)
        {
            // A malformed cookie from the server should not abort the login flow.
        }
    }

    private static Dictionary<string, string> ParseCookieString(string? cookie)
    {
        var result = new Dictionary<string, string>(StringComparer.Ordinal);
        if (string.IsNullOrWhiteSpace(cookie))
        {
            return result;
        }

        foreach (var segment in cookie.Split(';', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
        {
            var separator = segment.IndexOf('=');
            if (separator <= 0)
            {
                continue;
            }

            var name = segment[..separator].Trim();
            var value = segment[(separator + 1)..].Trim();
            if (name.Length == 0 || CookieAttributes.Contains(name))
            {
                continue;
            }

            result[name] = value;
        }

        return result;
    }

    private static string? GetMessage(JsonElement root) =>
        root.TryGetProperty("message", out var messageElement)
        && messageElement.ValueKind == JsonValueKind.String
            ? messageElement.GetString()
            : null;
}
