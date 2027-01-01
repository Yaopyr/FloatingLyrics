namespace FloatingLyrics.Core.Lyrics;

/// <summary>
/// Capabilities a lyrics provider declares. A provider that exposes
/// <see cref="WordTimed"/> may still return line-level lyrics for a track; the
/// flag describes the highest granularity it can serve.
/// </summary>
[Flags]
public enum LyricsCapabilities
{
    None = 0,

    /// <summary>The provider can return line-timed (LRC) lyrics.</summary>
    LineTimed = 1,

    /// <summary>The provider can return word-timed (YRC/KRC) lyrics.</summary>
    WordTimed = 2,

    /// <summary>
    /// The provider reads from a local, non-network source (e.g. files on
    /// disk). Such sources are exempt from the per-source timeout and the
    /// overall resolution budget: the resolver waits for them to finish
    /// instead of cancelling them.
    /// </summary>
    Local = 4,
}
