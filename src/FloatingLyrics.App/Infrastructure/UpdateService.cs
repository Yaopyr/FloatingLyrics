using System.IO;
using System.Net;
using System.Net.Http;
using System.Text.Json;
using FloatingLyrics.Core.Updates;

namespace FloatingLyrics.App.Infrastructure;

/// <summary>Outcome of one GitHub release check.</summary>
public enum UpdateCheckStatus
{
    UpToDate,
    UpdateAvailable,
    Busy,
    Failed,
}

/// <summary>
/// A definite check outcome: the status plus the discovered release or a
/// user-facing error message, so callers never mistake "skipped" or "failed"
/// for "up to date".
/// </summary>
public sealed record UpdateCheckResult(
    UpdateCheckStatus Status,
    UpdateInfo? Update,
    string? ErrorMessage);

/// <summary>A newer release discovered on GitHub.</summary>
public sealed record UpdateInfo(
    UpdateVersion Version,
    string Tag,
    string ReleaseUrl,
    string? Name);

/// <summary>
/// Checks the GitHub Releases API at most once per day, remembers the last
/// notified tag, and raises a callback only when a newer release appears to a
/// background check. It never sends user data and never blocks the UI thread.
/// </summary>
public sealed class UpdateService : IDisposable
{
    private const string LatestReleaseEndpoint =
        "https://api.github.com/repos/Yaopyr/FloatingLyrics/releases/latest";
    private const string NetworkErrorMessage = "无法连接到 GitHub，请检查网络后重试。";

    private static readonly TimeSpan CheckInterval = TimeSpan.FromHours(24);
    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web);
    private static readonly UpdateCheckResult UpToDateResult =
        new(UpdateCheckStatus.UpToDate, null, null);
    private static readonly UpdateCheckResult BusyResult =
        new(UpdateCheckStatus.Busy, null, null);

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
    /// Checks GitHub for a newer release. Background checks are throttled to
    /// once per day and return <see cref="UpdateCheckStatus.Busy"/> instead of
    /// waiting when another check holds the gate. Manual checks wait for a
    /// running check and bypass the throttle. The callback fires for background
    /// checks only; manual callers display the returned result themselves.
    /// </summary>
    public async Task<UpdateCheckResult> CheckAsync(bool manual = false)
    {
        if (_disposed)
        {
            return BusyResult;
        }

        try
        {
            if (manual)
            {
                await _checkGate.WaitAsync(_cts.Token).ConfigureAwait(false);
            }
            else if (!await _checkGate.WaitAsync(0).ConfigureAwait(false))
            {
                return BusyResult;
            }
        }
        catch (Exception)
        {
            // Disposed while waiting for the running check to finish.
            return BusyResult;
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
                return UpToDateResult;
            }

            using var response = await _http.GetAsync(LatestReleaseEndpoint, _cts.Token)
                .ConfigureAwait(false);
            if (response.StatusCode == HttpStatusCode.NotFound)
            {
                AppLog.Info("Update check: no published release.");
                SaveState(state with { LastCheckUtc = now, LastCheckedVersion = _currentReleaseVersion });
                return UpToDateResult;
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
                return UpToDateResult;
            }

            var info = new UpdateInfo(latest, tag, releaseUrl, name);
            var notify = !manual
                && !string.Equals(state.LastNotifiedTag, tag, StringComparison.Ordinal);
            SaveState(state with { LastNotifiedTag = tag });
            if (notify)
            {
                _onUpdateAvailable(info);
            }

            return new UpdateCheckResult(UpdateCheckStatus.UpdateAvailable, info, null);
        }
        catch (OperationCanceledException) when (_cts.IsCancellationRequested)
        {
            return BusyResult;
        }
        catch (Exception ex)
        {
            AppLog.Warn($"Update check failed: {ex.GetType().Name}: {ex.Message}");
            return new UpdateCheckResult(UpdateCheckStatus.Failed, null, NetworkErrorMessage);
        }
        finally
        {
            try
            {
                _checkGate.Release();
            }
            catch (ObjectDisposedException)
            {
                // Dispose can dispose the gate while this check is in flight at shutdown.
            }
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
