namespace FloatingLyrics.Core.Playback;

/// <summary>
/// Pure arbitration over playback readings. The first version consumes only the
/// raw SMTC reading; the memory-clock snapshot input is wired by a later ticket.
/// </summary>
public static class PlaybackArbiter
{
    /// <summary>
    /// Picks the clock source for a session from its SMTC reading: a usable
    /// duration selects the SMTC timeline; a missing timeline is safe
    /// no-progress for a NetEase session and wall-clock free-run otherwise.
    /// </summary>
    public static ClockSource Decide(bool isNetease, TimeSpan duration)
    {
        if (duration > TimeSpan.Zero)
        {
            return ClockSource.SmtcTimeline;
        }

        return isNetease ? ClockSource.NoProgress : ClockSource.FreeRun;
    }

    /// <summary>
    /// Non-seekable invariant: a NetEase session never exposes a seek or
    /// progress-drag capability (CanSeek=false by invariant); the progress
    /// line stays read-only. Non-NetEase sessions do not carry this restriction.
    /// </summary>
    public static bool IsNonSeekable(bool isNetease) => isNetease;
}
