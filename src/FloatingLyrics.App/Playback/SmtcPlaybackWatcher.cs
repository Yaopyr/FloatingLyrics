using FloatingLyrics.App.Infrastructure;
using FloatingLyrics.Core.Netease;
using Windows.Media.Control;

namespace FloatingLyrics.App.Playback;

public sealed class SmtcPlaybackWatcher(bool followAnyPlayer = false) : IPlaybackWatcher
{
    private static readonly TimeSpan PollInterval = TimeSpan.FromMilliseconds(500);

    private readonly bool _followAnyPlayer = followAnyPlayer;
    private CancellationTokenSource? _cancellation;
    private Task? _loop;
    private bool _disposed;

    public event Action<PlaybackSample?>? SampleReceived;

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

        while (!cancellationToken.IsCancellationRequested)
        {
            try
            {
                manager ??= await GlobalSystemMediaTransportControlsSessionManager
                    .RequestAsync()
                    .AsTask(cancellationToken)
                    .ConfigureAwait(false);

                Emit(await CaptureAsync(manager, cancellationToken).ConfigureAwait(false));
            }
            catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
            {
                break;
            }
            catch (Exception ex)
            {
                // A failed request may mean the session manager is unavailable (for
                // example after a shell restart), so ask for it again on the next tick.
                manager = null;
                AppLog.Warn($"SMTC poll failed: {ex.GetType().Name}: {ex.Message}");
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
        GlobalSystemMediaTransportControlsSessionManager manager,
        CancellationToken cancellationToken)
    {
        var session = SelectSession(manager.GetSessions());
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
            if (!_followAnyPlayer && !NeteaseSessionFilter.IsNetease(session.SourceAppUserModelId))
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
}
