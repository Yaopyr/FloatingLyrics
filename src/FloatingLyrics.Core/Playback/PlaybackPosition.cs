namespace FloatingLyrics.Core.Playback;

/// <summary>
/// Projects a position reported by SMTC at <c>LastUpdatedTime</c> forward to the
/// moment the sample was taken.
/// </summary>
public static class PlaybackPosition
{
    // A timeline update older than this is considered stale; projecting it would
    // overshoot far more than the player actually advanced.
    private static readonly TimeSpan MaxProjectionAge = TimeSpan.FromSeconds(3);

    public static TimeSpan Project(
        TimeSpan reportedPosition,
        bool isPlaying,
        DateTimeOffset lastUpdatedTime,
        DateTimeOffset sampledAt)
    {
        if (!isPlaying
            || lastUpdatedTime == default
            || sampledAt <= lastUpdatedTime
            || sampledAt - lastUpdatedTime > MaxProjectionAge)
        {
            return reportedPosition;
        }

        return reportedPosition + (sampledAt - lastUpdatedTime);
    }
}
