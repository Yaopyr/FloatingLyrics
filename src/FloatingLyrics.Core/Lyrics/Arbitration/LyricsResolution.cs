namespace FloatingLyrics.Core.Lyrics.Arbitration;

/// <summary>Highest lyric granularity a resolution carries.</summary>
public enum LyricGranularity
{
    None,

    /// <summary>Only line-timed (LRC) lyrics were resolved.</summary>
    LineTimed,

    /// <summary>Word-timed (YRC/KRC) lyrics were resolved.</summary>
    WordTimed,
}

/// <summary>A per-source diagnostic kept for logs: why a source contributed no
/// usable lyrics, or why a word candidate was rejected during arbitration.</summary>
public sealed record LyricResolutionNote(string ProviderId, string Reason);

/// <summary>
/// Outcome of the multi-source arbitration. <see cref="Found"/> is false when
/// every enabled source had no usable lyrics; <see cref="Notes"/> carries the
/// English diagnostics, including rejected word-upgrade candidates.
/// </summary>
public sealed record LyricsResolution(
    bool Found,
    string? ProviderId,
    string? DisplayName,
    LyricGranularity Level,
    LyricPayload? Payload,
    IReadOnlyList<LyricResolutionNote> Notes)
{
    public static LyricsResolution NotFound(IReadOnlyList<LyricResolutionNote> notes) =>
        new(false, null, null, LyricGranularity.None, null, notes);
}
