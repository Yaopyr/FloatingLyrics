namespace FloatingLyrics.App.Playback;

public interface IPlaybackController
{
    Task<bool> TryTogglePlayPauseAsync(CancellationToken cancellationToken = default);

    Task<bool> TrySkipNextAsync(CancellationToken cancellationToken = default);

    Task<bool> TrySkipPreviousAsync(CancellationToken cancellationToken = default);
}
