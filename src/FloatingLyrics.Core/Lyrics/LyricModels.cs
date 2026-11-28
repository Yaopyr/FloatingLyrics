namespace FloatingLyrics.Core.Lyrics;

public sealed record TimedText(TimeSpan Time, string Text);

public sealed record YrcUnit(string Text, TimeSpan AppearAt);

public sealed record YrcLine(TimeSpan Start, TimeSpan End, string Text, IReadOnlyList<YrcUnit> Units);
