namespace FloatingLyrics.Core.Lyrics;

public sealed record TimedText(TimeSpan Time, string Text);

/// <summary>
/// A single timed YRC segment. <paramref name="Duration"/> is the word singing
/// length in milliseconds; null (or zero) means the segment carries no
/// explicit duration and its end falls back to the next segment's start.
/// </summary>
public sealed record YrcUnit(string Text, TimeSpan AppearAt, bool SpaceBefore = false, TimeSpan? Duration = null);

public sealed record YrcLine(TimeSpan Start, TimeSpan End, string Text, IReadOnlyList<YrcUnit> Units);

public sealed record LyricUnitDraft(string Text, bool SpaceBefore);

public sealed record LyricUnit(string Text, TimeSpan AppearAt, bool SpaceBefore = false, TimeSpan End = default);

public sealed record LyricLine(
    TimeSpan Start,
    TimeSpan End,
    string Text,
    string? Translation,
    IReadOnlyList<LyricUnit> Units);

public sealed record LyricDocument(IReadOnlyList<LyricLine> Lines);
