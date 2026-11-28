using System.Globalization;
using System.Text;

namespace FloatingLyrics.Core.Lyrics;

public static class LyricUnitSplitter
{
    public static IReadOnlyList<LyricUnitDraft> Split(string text)
    {
        var units = new List<LyricUnitDraft>();
        if (string.IsNullOrEmpty(text))
        {
            return units;
        }

        var word = new StringBuilder();
        var wordSpaceBefore = false;
        var pendingSpace = false;

        void FlushWord()
        {
            if (word.Length == 0)
            {
                return;
            }

            units.Add(new LyricUnitDraft(word.ToString(), wordSpaceBefore));
            word.Clear();
            wordSpaceBefore = false;
        }

        var elements = StringInfo.GetTextElementEnumerator(text);
        while (elements.MoveNext())
        {
            var element = (string)elements.Current;
            var rune = Rune.GetRuneAt(element, 0);

            if (Rune.IsWhiteSpace(rune))
            {
                FlushWord();
                pendingSpace = true;
                continue;
            }

            if (IsCjkScript(rune))
            {
                FlushWord();
                units.Add(new LyricUnitDraft(element, pendingSpace));
                pendingSpace = false;
                continue;
            }

            if (IsWordRune(rune))
            {
                if (word.Length == 0)
                {
                    // CJK text carries no spaces, so a latin word after it needs a visual gap.
                    wordSpaceBefore = pendingSpace || EndsWithCjkLike(units);
                    pendingSpace = false;
                }

                word.Append(element);
                continue;
            }

            if (IsPunctuation(rune))
            {
                if (word.Length > 0)
                {
                    word.Append(element);
                    continue;
                }

                if (units.Count > 0)
                {
                    var last = units[^1];
                    units[^1] = last with { Text = last.Text + element };
                    pendingSpace = false;
                    continue;
                }

                units.Add(new LyricUnitDraft(element, pendingSpace));
                pendingSpace = false;
                continue;
            }

            FlushWord();
            units.Add(new LyricUnitDraft(element, pendingSpace));
            pendingSpace = false;
        }

        FlushWord();
        return units;
    }

    private static bool EndsWithCjkLike(List<LyricUnitDraft> units)
    {
        var lastText = units.Count > 0 ? units[^1].Text : string.Empty;
        if (lastText.Length == 0)
        {
            return false;
        }

        var lastRune = lastText.EnumerateRunes().Last();
        return IsCjkScript(lastRune) || IsCjkPunctuation(lastRune);
    }

    private static bool IsWordRune(Rune rune) =>
        Rune.IsLetterOrDigit(rune)
        || rune.Value == '\''
        || rune.Value == '\u2019'
        || rune.Value == '-'
        || rune.Value == '\u2010'
        || rune.Value == '\u2011';

    private static bool IsPunctuation(Rune rune) =>
        Rune.GetUnicodeCategory(rune) is
            UnicodeCategory.ConnectorPunctuation
            or UnicodeCategory.DashPunctuation
            or UnicodeCategory.OpenPunctuation
            or UnicodeCategory.ClosePunctuation
            or UnicodeCategory.InitialQuotePunctuation
            or UnicodeCategory.FinalQuotePunctuation
            or UnicodeCategory.OtherPunctuation;

    private static bool IsCjkScript(Rune rune) =>
        rune.Value is >= 0x3400 and <= 0x4DBF
        or >= 0x4E00 and <= 0x9FFF
        or >= 0xF900 and <= 0xFAFF
        or >= 0x3040 and <= 0x30FF
        or >= 0x31F0 and <= 0x31FF
        or >= 0xAC00 and <= 0xD7AF
        or >= 0x1100 and <= 0x11FF
        or >= 0x3130 and <= 0x318F
        or >= 0x20000 and <= 0x2FA1F;

    private static bool IsCjkPunctuation(Rune rune) =>
        rune.Value is >= 0x3000 and <= 0x303F
        or >= 0xFF01 and <= 0xFF65;
}
