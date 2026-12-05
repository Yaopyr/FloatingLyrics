namespace FloatingLyrics.Core.Playback;

/// <summary>
/// The parts of an SMTC session that session selection needs. <c>IsReadable</c>
/// is false when the session's playback state could not be inspected.
/// </summary>
public readonly record struct SmtcSessionInfo(
    bool IsNetease,
    bool IsReadable,
    bool IsPlaying,
    DateTimeOffset LastUpdated);

public static class SmtcSessionSelection
{
    /// <summary>
    /// Returns the index of the session the overlay should follow, or -1.
    /// Mirrors the old watcher: the first playing match wins, otherwise the
    /// most recently updated paused match. Unreadable sessions never win but
    /// still count as a NetEase match when their app id says so.
    /// </summary>
    public static int Select(IReadOnlyList<SmtcSessionInfo> sessions, bool followAnyPlayer)
    {
        var best = -1;
        var bestUpdated = DateTimeOffset.MinValue;

        for (var index = 0; index < sessions.Count; index++)
        {
            var session = sessions[index];
            if (!followAnyPlayer && !session.IsNetease)
            {
                continue;
            }

            if (!session.IsReadable)
            {
                continue;
            }

            if (session.IsPlaying)
            {
                return index;
            }

            if (best < 0 || session.LastUpdated > bestUpdated)
            {
                best = index;
                bestUpdated = session.LastUpdated;
            }
        }

        return best;
    }
}
