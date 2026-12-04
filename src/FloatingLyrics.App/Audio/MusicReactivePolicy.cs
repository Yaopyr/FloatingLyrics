namespace FloatingLyrics.App.Audio;

/// <summary>
/// Pure capture policy: audio is only sampled when the feature is enabled, the
/// overlay is actually seen by the user, lyrics are on screen, and playback is live.
/// </summary>
public static class MusicReactivePolicy
{
    public static bool ShouldCapture(
        bool enabled,
        bool userVisible,
        bool hasVisibleLyrics,
        bool playbackActive) =>
        enabled && userVisible && hasVisibleLyrics && playbackActive;
}
