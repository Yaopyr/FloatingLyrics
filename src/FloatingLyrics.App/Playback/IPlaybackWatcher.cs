namespace FloatingLyrics.App.Playback;

public interface IPlaybackWatcher : IAsyncDisposable
{
    event Action<PlaybackSample?>? SampleReceived;

    Task StartAsync(CancellationToken cancellationToken = default);
}
