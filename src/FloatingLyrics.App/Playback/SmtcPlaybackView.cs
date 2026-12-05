using FloatingLyrics.App.Infrastructure;
using Windows.Media.Control;

namespace FloatingLyrics.App.Playback;

/// <summary>
/// One consumer of <see cref="SmtcSessionHub"/>: a selection policy, the last
/// selected session for transport controls, and the sample event consumers
/// already know from <see cref="IPlaybackWatcher"/>.
/// </summary>
internal sealed class SmtcPlaybackView : IPlaybackWatcher, IPlaybackController
{
    private readonly SmtcSessionHub _hub;
    private bool _disposed;

    // The last track fingerprint logged by a capture for this view.
    private string? _loggedTrackKey;

    internal SmtcPlaybackView(SmtcSessionHub hub, bool followAnyPlayer)
    {
        _hub = hub;
        FollowAnyPlayer = followAnyPlayer;
    }

    public event Action<PlaybackSample?>? SampleReceived;

    /// <summary>
    /// Updated from the configuration service; read once per poll iteration.
    /// </summary>
    public bool FollowAnyPlayer { get; set; }

    /// <summary>
    /// The session selected by the latest poll, used by the transport controls.
    /// </summary>
    internal volatile GlobalSystemMediaTransportControlsSession? SelectedSession;

    public Task StartAsync(CancellationToken cancellationToken = default) =>
        _hub.StartAsync(cancellationToken);

    public ValueTask DisposeAsync()
    {
        if (_disposed)
        {
            return ValueTask.CompletedTask;
        }

        _disposed = true;
        return _hub.UnregisterAsync(this);
    }

    public Task<bool> TryTogglePlayPauseAsync(CancellationToken cancellationToken = default) =>
        _hub.TryControlAsync(
            this,
            static session => session.TryTogglePlayPauseAsync(),
            "play/pause toggle",
            cancellationToken);

    public Task<bool> TrySkipNextAsync(CancellationToken cancellationToken = default) =>
        _hub.TryControlAsync(
            this,
            static session => session.TrySkipNextAsync(),
            "skip next",
            cancellationToken);

    public Task<bool> TrySkipPreviousAsync(CancellationToken cancellationToken = default) =>
        _hub.TryControlAsync(
            this,
            static session => session.TrySkipPreviousAsync(),
            "skip previous",
            cancellationToken);

    internal void Emit(PlaybackSample? sample)
    {
        if (_disposed)
        {
            return;
        }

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

    /// <summary>
    /// Records the track a capture is delivering and reports whether it is a
    /// transition for this view.
    /// </summary>
    internal bool NoteTrack(string trackKey)
    {
        if (string.Equals(trackKey, _loggedTrackKey, StringComparison.Ordinal))
        {
            return false;
        }

        _loggedTrackKey = trackKey;
        return true;
    }
}
