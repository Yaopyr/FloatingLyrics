namespace FloatingLyrics.App.Playback;

/// <summary>
/// Pure delivery rule for memory-clock snapshots: a replayed memory snapshot
/// belongs only to the view group following the NetEase SMTC session it was
/// captured against. Views that follow another player (or have no selected
/// session) must not receive NetEase memory readings, so a stale or foreign
/// snapshot cannot drive their song transition or clock.
/// </summary>
internal static class NetEaseMemoryDelivery
{
    /// <summary>
    /// True when the view's currently selected session is the NetEase session
    /// the memory snapshot was captured for. The sessions are compared by
    /// reference: two distinct SMTC sessions never match, even if alike.
    /// </summary>
    public static bool ReceivesNetEaseMemory(object? selectedSession, object? neteaseSession) =>
        selectedSession is not null
        && neteaseSession is not null
        && ReferenceEquals(selectedSession, neteaseSession);
}
