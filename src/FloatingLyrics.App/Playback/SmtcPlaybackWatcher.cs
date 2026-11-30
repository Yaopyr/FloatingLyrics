using FloatingLyrics.App.Infrastructure;
using FloatingLyrics.Core.Netease;
using Windows.Foundation;
using Windows.Media.Control;
using Windows.Storage.Streams;

namespace FloatingLyrics.App.Playback;

public sealed class SmtcPlaybackWatcher(bool followAnyPlayer = false) : IPlaybackWatcher, IPlaybackController
{
    private static readonly TimeSpan PollInterval = TimeSpan.FromMilliseconds(500);

    private CancellationTokenSource? _cancellation;
    private Task? _loop;
    private bool _disposed;

    // The session selected by the latest poll, used by the transport controls.
    private volatile GlobalSystemMediaTransportControlsSession? _session;

    // Cover art is cached per track key so it is read only once per song.
    private string? _coverKey;
    private byte[]? _coverBytes;

    // The last set of session identifiers logged while no NetEase match existed.
    private string? _loggedSessionIds;

    // The last track fingerprint logged, so each song transition is visible in
    // the log without repeating every 500 ms poll.
    private string? _loggedTrackKey;

    public event Action<PlaybackSample?>? SampleReceived;

    /// <summary>
    /// Updated from the configuration service; read once per poll iteration.
    /// </summary>
    public bool FollowAnyPlayer { get; set; } = followAnyPlayer;

    public Task StartAsync(CancellationToken cancellationToken = default)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        if (_loop is not null)
        {
            throw new InvalidOperationException("The playback watcher has already been started.");
        }

        var cancellation = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        _cancellation = cancellation;
        _loop = Task.Run(() => PollLoopAsync(cancellation.Token), CancellationToken.None);
        return Task.CompletedTask;
    }

    public async ValueTask DisposeAsync()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        _cancellation?.Cancel();

        if (_loop is not null)
        {
            try
            {
                await _loop.ConfigureAwait(false);
            }
            catch (OperationCanceledException)
            {
                // Cancellation is the normal shutdown path.
            }
        }

        _cancellation?.Dispose();
        _cancellation = null;
        _loop = null;
    }

    private async Task PollLoopAsync(CancellationToken cancellationToken)
    {
        GlobalSystemMediaTransportControlsSessionManager? manager = null;
        var failing = false;

        while (!cancellationToken.IsCancellationRequested)
        {
            PlaybackSample? sample = null;
            string? failure = null;

            if (manager is null)
            {
                try
                {
                    manager = await GlobalSystemMediaTransportControlsSessionManager
                        .RequestAsync()
                        .AsTask(cancellationToken)
                        .ConfigureAwait(false);
                }
                catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
                {
                    break;
                }
                catch (Exception ex)
                {
                    failure = $"session manager request failed ({Describe(ex)})";
                }
            }

            if (manager is not null && failure is null)
            {
                IReadOnlyList<GlobalSystemMediaTransportControlsSession>? sessions = null;
                try
                {
                    sessions = manager.GetSessions();
                }
                catch (Exception ex)
                {
                    // A manager whose handle is stale must be acquired again.
                    manager = null;
                    failure = $"session manager unavailable ({Describe(ex)})";
                }

                if (sessions is not null)
                {
                    try
                    {
                        sample = await CaptureAsync(sessions, cancellationToken).ConfigureAwait(false);
                    }
                    catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
                    {
                        break;
                    }
                    catch (Exception ex)
                    {
                        // A single broken session must not discard a healthy manager;
                        // the log line below is only written when the state changes.
                        failure = $"sample read failed ({Describe(ex)})";
                    }
                }
            }

            if (failure is null)
            {
                if (failing)
                {
                    AppLog.Info("SMTC polling recovered.");
                    failing = false;
                }

                Emit(sample);
            }
            else
            {
                if (!failing)
                {
                    AppLog.Warn($"SMTC poll failed: {failure}");
                    failing = true;
                }

                Emit(null);
            }

            try
            {
                await Task.Delay(PollInterval, cancellationToken).ConfigureAwait(false);
            }
            catch (OperationCanceledException)
            {
                break;
            }
        }
    }

    private async Task<PlaybackSample?> CaptureAsync(
        IReadOnlyList<GlobalSystemMediaTransportControlsSession> sessions,
        CancellationToken cancellationToken)
    {
        var session = SelectSession(sessions);
        _session = session;
        if (session is null)
        {
            return null;
        }

        var media = await session
            .TryGetMediaPropertiesAsync()
            .AsTask(cancellationToken)
            .ConfigureAwait(false);
        var timeline = session.GetTimelineProperties();
        var playback = session.GetPlaybackInfo();

        var title = media.Title ?? string.Empty;
        var artist = media.Artist ?? string.Empty;
        var duration = Clamp(timeline.EndTime);
        var sourceId = session.SourceAppUserModelId ?? string.Empty;
        var trackKey = $"{title}|{artist}|{duration}|{sourceId}";
        if (!string.Equals(trackKey, _loggedTrackKey, StringComparison.Ordinal))
        {
            _loggedTrackKey = trackKey;
            AppLog.Info(
                $"SMTC track: '{title}' - '{artist}' (duration {duration.TotalSeconds:F0}s, {playback.PlaybackStatus}, source={sourceId}).");
        }

        var coverBytes = await ResolveCoverAsync(media, trackKey, cancellationToken)
            .ConfigureAwait(false);

        var controls = playback.Controls;
        return new PlaybackSample(
            title,
            artist,
            duration,
            Clamp(timeline.Position),
            playback.PlaybackStatus == GlobalSystemMediaTransportControlsSessionPlaybackStatus.Playing,
            DateTimeOffset.Now,
            sourceId,
            new PlaybackCapabilities(
                controls?.IsPreviousEnabled == true,
                controls?.IsPlayPauseToggleEnabled == true,
                controls?.IsNextEnabled == true),
            coverBytes);
    }

    /// <summary>
    /// Reads the thumbnail for a new track and caches the bytes; failures yield
    /// <c>null</c> without interrupting polling.
    /// </summary>
    private async Task<byte[]?> ResolveCoverAsync(
        GlobalSystemMediaTransportControlsSessionMediaProperties media,
        string trackKey,
        CancellationToken cancellationToken)
    {
        if (string.Equals(trackKey, _coverKey, StringComparison.Ordinal))
        {
            return _coverBytes;
        }

        _coverKey = trackKey;
        _coverBytes = null;

        var thumbnail = media.Thumbnail;
        if (thumbnail is null)
        {
            return null;
        }

        try
        {
            using var stream = await thumbnail
                .OpenReadAsync()
                .AsTask(cancellationToken)
                .ConfigureAwait(false);
            if (stream.Size == 0)
            {
                return null;
            }

            var buffer = new byte[(int)stream.Size];
            using var input = stream.GetInputStreamAt(0);
            using var reader = new DataReader(input);
            var loaded = (int)await reader
                .LoadAsync((uint)buffer.Length)
                .AsTask(cancellationToken)
                .ConfigureAwait(false);
            if (loaded != buffer.Length)
            {
                Array.Resize(ref buffer, loaded);
            }

            reader.ReadBytes(buffer);
            _coverBytes = buffer;
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception ex)
        {
            // Cover art is optional; a failed read must not break playback polling.
            AppLog.Warn($"SMTC cover read failed: {Describe(ex)}");
            _coverBytes = null;
        }

        return _coverBytes;
    }

    public Task<bool> TryTogglePlayPauseAsync(CancellationToken cancellationToken = default) =>
        TryControlAsync(
            static session => session.TryTogglePlayPauseAsync(),
            "play/pause toggle",
            cancellationToken);

    public Task<bool> TrySkipNextAsync(CancellationToken cancellationToken = default) =>
        TryControlAsync(
            static session => session.TrySkipNextAsync(),
            "skip next",
            cancellationToken);

    public Task<bool> TrySkipPreviousAsync(CancellationToken cancellationToken = default) =>
        TryControlAsync(
            static session => session.TrySkipPreviousAsync(),
            "skip previous",
            cancellationToken);

    private async Task<bool> TryControlAsync(
        Func<GlobalSystemMediaTransportControlsSession, IAsyncOperation<bool>> operation,
        string operationName,
        CancellationToken cancellationToken)
    {
        var session = _session;
        if (session is null)
        {
            return false;
        }

        try
        {
            return await operation(session)
                .AsTask(cancellationToken)
                .ConfigureAwait(false);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            return false;
        }
        catch (Exception ex)
        {
            AppLog.Warn($"SMTC {operationName} failed: {Describe(ex)}");
            return false;
        }
    }

    private GlobalSystemMediaTransportControlsSession? SelectSession(
        IReadOnlyList<GlobalSystemMediaTransportControlsSession> sessions)
    {
        GlobalSystemMediaTransportControlsSession? mostRecent = null;
        var mostRecentUpdate = DateTimeOffset.MinValue;
        var matchedNetease = false;

        foreach (var session in sessions)
        {
            if (!FollowAnyPlayer && !NeteaseSessionFilter.IsNetease(session.SourceAppUserModelId))
            {
                continue;
            }

            matchedNetease = true;
            try
            {
                if (session.GetPlaybackInfo().PlaybackStatus
                    == GlobalSystemMediaTransportControlsSessionPlaybackStatus.Playing)
                {
                    return session;
                }

                var updatedAt = session.GetTimelineProperties().LastUpdatedTime;
                if (mostRecent is null || updatedAt > mostRecentUpdate)
                {
                    mostRecent = session;
                    mostRecentUpdate = updatedAt;
                }
            }
            catch (Exception ex)
            {
                AppLog.Warn($"SMTC session inspection failed: {ex.GetType().Name}: {ex.Message}");
            }
        }

        if (!FollowAnyPlayer && !matchedNetease)
        {
            LogUnmatchedSessions(sessions);
        }

        return mostRecent;
    }

    private void LogUnmatchedSessions(
        IReadOnlyList<GlobalSystemMediaTransportControlsSession> sessions)
    {
        var ids = sessions.Count == 0
            ? "<none>"
            : string.Join(
                ", ",
                sessions.Select(session =>
                    string.IsNullOrWhiteSpace(session.SourceAppUserModelId)
                        ? "<unknown>"
                        : session.SourceAppUserModelId));
        if (string.Equals(ids, _loggedSessionIds, StringComparison.Ordinal))
        {
            return;
        }

        _loggedSessionIds = ids;
        AppLog.Info($"SMTC sessions without a NetEase match: {ids}");
    }

    private void Emit(PlaybackSample? sample)
    {
        try
        {
            SampleReceived?.Invoke(sample);
        }
        catch (Exception ex)
        {
            // A faulty subscriber must not stop the polling loop.
            AppLog.Error("Playback sample handler failed.", ex);
        }
    }

    private static TimeSpan Clamp(TimeSpan value) => value < TimeSpan.Zero ? TimeSpan.Zero : value;

    private static string Describe(Exception exception) =>
        $"{exception.GetType().Name}: {exception.Message}";
}
