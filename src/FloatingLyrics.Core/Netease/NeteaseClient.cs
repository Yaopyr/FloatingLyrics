using System.Net;
using System.Text.Json;

namespace FloatingLyrics.Core.Netease;

public sealed class NeteaseClient : IDisposable
{
    private const string BaseUrl = "https://music.163.com";
    private const string UnikeyPath = "/weapi/login/qrcode/unikey";
    private const string ClientLoginPath = "/weapi/login/qrcode/client/login";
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
    private readonly Dictionary<string, string> _cookies = new(StringComparer.Ordinal);
    private readonly CookieContainer _cookieContainer = new();
    private readonly HttpClient _http;
    private readonly bool _usesCookieContainer;
    private bool _disposed;

    public NeteaseClient(ICredentialStore store, HttpMessageHandler? handler = null, TimeSpan? retryDelay = null)
    {
        _store = store ?? throw new ArgumentNullException(nameof(store));
        _retryDelay = retryDelay ?? TimeSpan.FromMilliseconds(300);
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

    private async Task<JsonDocument?> PostWeApiAsync(
        string path,
        string jsonPayload,
        CancellationToken cancellationToken)
    {
        for (var attempt = 1; attempt <= MaxAttempts; attempt++)
        {
            cancellationToken.ThrowIfCancellationRequested();

            try
            {
                var (parameters, encSecKey) = WeApiCrypto.Encrypt(jsonPayload);
                using var form = new FormUrlEncodedContent(new Dictionary<string, string>
                {
                    ["params"] = parameters,
                    ["encSecKey"] = encSecKey,
                });

                using var request = new HttpRequestMessage(HttpMethod.Post, new Uri(BaseUri, path))
                {
                    Content = form,
                };
                request.Headers.TryAddWithoutValidation("User-Agent", BrowserUserAgent);
                request.Headers.TryAddWithoutValidation("Referer", BaseUrl + "/");

                using var response = await _http
                    .SendAsync(request, cancellationToken)
                    .ConfigureAwait(false);

                if (!response.IsSuccessStatusCode)
                {
                    if (attempt < MaxAttempts)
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
