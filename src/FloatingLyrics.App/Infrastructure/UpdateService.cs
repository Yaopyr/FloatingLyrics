using System.IO;
using System.Net;
using System.Net.Http;
using System.Text.Json;
using FloatingLyrics.Core.Updates;

namespace FloatingLyrics.App.Infrastructure;

/// <summary>A newer release discovered on GitHub.</summary>
public sealed record UpdateInfo(
    UpdateVersion Version,
    string Tag,
    string ReleaseUrl,
    string? Name);

/// <summary>
/// Checks the GitHub Releases API at most once per day, remembers the last
/// notified tag, and raises a callback only when a newer release appears. It
/// never sends user data and never blocks the UI thread.
/// </summary>
public sealed class UpdateService : IDisposable
{
    private const string LatestReleaseEndpoint =
        "https://api.github.com/repos/Yaopyr/FloatingLyrics/releases/latest";

    private static readonly TimeSpan CheckInterval = TimeSpan.FromHours(24);
    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web);

    private readonly HttpClient _http;
    private readonly string _stateFile;
    private readonly string _currentVersion;
    private readonly string _currentReleaseVersion;
    private readonly Action<UpdateInfo> _onUpdateAvailable;
    private readonly CancellationTokenSource _cts = new();
    private readonly SemaphoreSlim _checkGate = new(1, 1);
    private bool _disposed;

    public UpdateService(
        string currentVersion,
        string stateFile,
        Action<UpdateInfo> onUpdateAvailable,
        HttpMessageHandler? handler = null)
    {
        if (!UpdateVersion.TryParse(currentVersion, out var parsedCurrent))
        {
            throw new ArgumentException("A numeric version is required.", nameof(currentVersion));
        }

        _currentVersion = currentVersion;
        _currentReleaseVersion = parsedCurrent.ToString();
        _stateFile = stateFile ?? throw new ArgumentNullException(nameof(stateFile));
        _onUpdateAvailable = onUpdateAvailable ?? throw new ArgumentNullException(nameof(onUpdateAvailable));
        _http = handler is null ? new HttpClient() : new HttpClient(handler, disposeHandler: true);
        _http.Timeout = TimeSpan.FromSeconds(10);
        _http.DefaultRequestHeaders.UserAgent.ParseAdd($"FloatingLyrics/{currentVersion}");
        _http.DefaultRequestHeaders.Accept.ParseAdd("application/vnd.github+json");
    }

    /// <summary>
    /// Checks GitHub for a newer release. Returns the update when one exists;
    /// callers may still rely on the callback for notification delivery.
    /// </summary>
    public async Task<UpdateInfo?> CheckAsync(bool manual = false)
    {
        if (_disposed || !await _checkGate.WaitAsync(0).ConfigureAwait(false))
        {
            return null;
        }

        try
        {
            var state = LoadState();
            var now = DateTimeOffset.UtcNow;
            var versionChanged = !string.Equals(
                state.LastCheckedVersion,
                _currentReleaseVersion,
                StringComparison.Ordinal);
            if (!manual && !versionChanged && now - state.LastCheckUtc < CheckInterval)
            {
                return null;
            }

            using var response = await _http.GetAsync(LatestReleaseEndpoint, _cts.Token)
                .ConfigureAwait(false);
            if (response.StatusCode == HttpStatusCode.NotFound)
            {
                AppLog.Info("Update check: no published release.");
                SaveState(state with { LastCheckUtc = now, LastCheckedVersion = _currentReleaseVersion });
                return null;
            }

            response.EnsureSuccessStatusCode();
            await using var stream = await response.Content.ReadAsStreamAsync(_cts.Token)
                .ConfigureAwait(false);
            using var document = await JsonDocument.ParseAsync(stream, default, _cts.Token)
                .ConfigureAwait(false);

            var root = document.RootElement;
            var tag = root.TryGetProperty("tag_name", out var tagElement)
                ? tagElement.GetString()
                : null;
            var releaseUrl = root.TryGetProperty("html_url", out var urlElement)
                ? urlElement.GetString()
                : null;
            var name = root.TryGetProperty("name", out var nameElement)
                ? nameElement.GetString()
                : null;
            AppLog.Info($"Update check: latest={tag ?? "none"}, current={_currentVersion}.");

            state = state with { LastCheckUtc = now, LastCheckedVersion = _currentReleaseVersion };
            if (string.IsNullOrWhiteSpace(tag)
                || string.IsNullOrWhiteSpace(releaseUrl)
                || !UpdateVersion.TryParse(tag, out var latest)
                || !UpdateVersion.TryParse(_currentVersion, out var current)
                || latest.CompareTo(current) <= 0)
            {
                SaveState(state);
                return null;
            }

            var info = new UpdateInfo(latest, tag, releaseUrl, name);
            if (string.Equals(state.LastNotifiedTag, tag, StringComparison.Ordinal))
            {
                SaveState(state);
                return info;
            }

            SaveState(state with { LastNotifiedTag = tag });
            _onUpdateAvailable(info);
            return info;
        }
        catch (OperationCanceledException) when (_cts.IsCancellationRequested)
        {
            return null;
        }
        catch (Exception ex)
        {
            AppLog.Warn($"Update check failed: {ex.GetType().Name}: {ex.Message}");
            return null;
        }
        finally
        {
            _checkGate.Release();
        }
    }

    private UpdateState LoadState()
    {
        try
        {
            if (!File.Exists(_stateFile))
            {
                return new UpdateState(DateTimeOffset.MinValue, null, null);
            }

            var json = File.ReadAllText(_stateFile);
            return JsonSerializer.Deserialize<UpdateState>(json, JsonOptions)
                ?? new UpdateState(DateTimeOffset.MinValue, null, null);
        }
        catch (Exception ex)
        {
            AppLog.Warn($"Update state could not be read: {ex.Message}");
            return new UpdateState(DateTimeOffset.MinValue, null, null);
        }
    }

    private void SaveState(UpdateState state)
    {
        try
        {
            var directory = Path.GetDirectoryName(_stateFile);
            if (!string.IsNullOrWhiteSpace(directory))
            {
                Directory.CreateDirectory(directory);
            }

            File.WriteAllText(_stateFile, JsonSerializer.Serialize(state, JsonOptions));
        }
        catch (Exception ex)
        {
            AppLog.Warn($"Update state could not be saved: {ex.Message}");
        }
    }

    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        _cts.Cancel();
        _cts.Dispose();
        _checkGate.Dispose();
        _http.Dispose();
    }

    private sealed record UpdateState(
        DateTimeOffset LastCheckUtc,
        string? LastNotifiedTag,
        string? LastCheckedVersion);
}
