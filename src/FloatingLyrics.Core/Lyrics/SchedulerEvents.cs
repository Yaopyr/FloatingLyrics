namespace FloatingLyrics.Core.Lyrics;

public enum LyricEventKind
{
    Reset,
    LineShown,
    UnitShown,
    LineHidden,
}

public sealed record LyricEvent(LyricEventKind Kind, int LineIndex, int UnitIndex, bool Animate);
