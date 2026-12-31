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
}
