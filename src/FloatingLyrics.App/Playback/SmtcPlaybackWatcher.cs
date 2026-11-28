using FloatingLyrics.App.Infrastructure;
using FloatingLyrics.Core.Netease;
using Windows.Media.Control;

namespace FloatingLyrics.App.Playback;

public sealed class SmtcPlaybackWatcher(bool followAnyPlayer = false) : IPlaybackWatcher
{
    private static readonly TimeSpan PollInterval = TimeSpan.FromMilliseconds(500);

    private CancellationTokenSource? _cancellation;
    private Task? _loop;
    private bool _disposed;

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

        return new PlaybackSample(
            media.Title ?? string.Empty,
            media.Artist ?? string.Empty,
            Clamp(timeline.EndTime),
            Clamp(timeline.Position),
            playback.PlaybackStatus == GlobalSystemMediaTransportControlsSessionPlaybackStatus.Playing,
            DateTimeOffset.Now,
            session.SourceAppUserModelId ?? string.Empty);
    }

    private GlobalSystemMediaTransportControlsSession? SelectSession(
        IReadOnlyList<GlobalSystemMediaTransportControlsSession> sessions)
    {
        GlobalSystemMediaTransportControlsSession? mostRecent = null;
        var mostRecentUpdate = DateTimeOffset.MinValue;

        foreach (var session in sessions)
        {
            if (!FollowAnyPlayer && !NeteaseSessionFilter.IsNetease(session.SourceAppUserModelId))
            {
                continue;
            }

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

        return mostRecent;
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
