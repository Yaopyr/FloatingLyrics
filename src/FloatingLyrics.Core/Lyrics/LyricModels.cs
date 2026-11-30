namespace FloatingLyrics.Core.Lyrics;

public sealed record TimedText(TimeSpan Time, string Text);

public sealed record YrcUnit(string Text, TimeSpan AppearAt, bool SpaceBefore = false);

public sealed record YrcLine(TimeSpan Start, TimeSpan End, string Text, IReadOnlyList<YrcUnit> Units);

public sealed record LyricUnitDraft(string Text, bool SpaceBefore);

public sealed record LyricUnit(string Text, TimeSpan AppearAt, bool SpaceBefore);

public sealed record LyricLine(
    TimeSpan Start,
    TimeSpan End,
    string Text,
    string? Translation,
    IReadOnlyList<LyricUnit> Units);

public sealed record LyricDocument(IReadOnlyList<LyricLine> Lines);
