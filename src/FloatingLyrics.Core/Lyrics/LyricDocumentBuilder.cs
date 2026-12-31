using System.Diagnostics;
using System.Text;

namespace FloatingLyrics.Core.Lyrics;

public sealed class LyricDocumentBuilder
{
    /// <summary>
    /// Upper bound for per-line animation units. An overloaded line keeps its
    /// full text: the overflow units are merged into the last kept unit.
    /// </summary>
    public const int MaxUnitsPerLine = 80;

    private static readonly TimeSpan TranslationWindow = TimeSpan.FromSeconds(1);
    private static readonly TimeSpan MinLineDuration = TimeSpan.FromSeconds(1);
    private static readonly TimeSpan LastLineDuration = TimeSpan.FromSeconds(4);

    public LyricDocument Build(
        string? lrc,
        string? translationLrc,
        string? wordLyrics,
        WordFormat wordFormat = WordFormat.Yrc)
    {
        var translations = LrcParser.Parse(translationLrc);

        // KRC decoding is owned by the later kugou provider ticket; until it
        // lands, a KRC word document is ignored and the line-level LRC path
        // is used instead, exactly like a provider that returned LRC only.
        var usableWordLines = wordFormat == WordFormat.Yrc
            ? YrcParser.TryParse(wordLyrics)?
                .Where(line => !string.IsNullOrWhiteSpace(line.Text))
                .ToList()
            : null;

        return usableWordLines is { Count: > 0 }
            ? BuildFromYrc(usableWordLines, translations)
            : BuildFromLrc(LrcParser.Parse(lrc), translations);
    }

    private static LyricDocument BuildFromYrc(
        IReadOnlyList<YrcLine> yrcLines,
        IReadOnlyList<TimedText> translations)
    {
        var ordered = yrcLines
            .OrderBy(line => line.Start)
            .ToList();

        var lines = new List<LyricLine>(ordered.Count);
        for (var i = 0; i < ordered.Count; i++)
        {
            var source = ordered[i];
            var nextStart = i + 1 < ordered.Count ? ordered[i + 1].Start : (TimeSpan?)null;
            var end = ResolveYrcEnd(source, nextStart);

            var units = source.Units.Count > 0
                ? ExpandYrcUnits(source.Units, end)
                : DistributeUnits(source.Text, source.Start, end);

            lines.Add(new LyricLine(
                source.Start,
                end,
                source.Text,
                FindTranslation(translations, source.Start),
                CapUnits(units, source.Text)));
        }

        return new LyricDocument(lines);
    }

    private static LyricDocument BuildFromLrc(
        IReadOnlyList<TimedText> lrcLines,
        IReadOnlyList<TimedText> translations)
    {
        var ordered = lrcLines
            .Where(line => !string.IsNullOrWhiteSpace(line.Text))
            .OrderBy(line => line.Time)
            .ToList();

        var lines = new List<LyricLine>(ordered.Count);
        for (var i = 0; i < ordered.Count; i++)
        {
            var source = ordered[i];
            var end = i + 1 < ordered.Count
                ? ResolveLrcEnd(source.Time, ordered[i + 1].Time)
                : source.Time + LastLineDuration;

            lines.Add(new LyricLine(
                source.Time,
                end,
                source.Text,
                FindTranslation(translations, source.Time),
                CapUnits(DistributeUnits(source.Text, source.Time, end), source.Text)));
        }

        return new LyricDocument(lines);
    }

    private static TimeSpan ResolveYrcEnd(YrcLine line, TimeSpan? nextStart)
    {
        if (line.End > line.Start)
        {
            return line.End;
        }

        return nextStart is { } next && next > line.Start ? next : line.Start + MinLineDuration;
    }

    private static TimeSpan ResolveLrcEnd(TimeSpan start, TimeSpan nextStart) =>
        nextStart > start ? nextStart : start + MinLineDuration;

    private static IReadOnlyList<LyricUnit> DistributeUnits(string text, TimeSpan start, TimeSpan end) =>
        UnitTiming.Distribute(start, end, LyricUnitSplitter.Split(text));

    /// <summary>
    /// Splits each YRC unit with the same punctuation rules as LRC lines. When a
    /// timed unit expands, its fragments share the unit's own singing window and
    /// the first fragment keeps the unit's leading space.
    /// </summary>
    private static IReadOnlyList<LyricUnit> ExpandYrcUnits(
        IReadOnlyList<YrcUnit> units,
        TimeSpan lineEnd)
    {
        var result = new List<LyricUnit>(units.Count);
        for (var index = 0; index < units.Count; index++)
        {
            var unit = units[index];
            var nextAppearAt = index + 1 < units.Count ? units[index + 1].AppearAt : (TimeSpan?)null;
            var unitEnd = ResolveYrcUnitEnd(unit, nextAppearAt, lineEnd);

            var drafts = LyricUnitSplitter.Split(unit.Text).ToList();
            if (drafts.Count <= 1)
            {
                result.Add(new LyricUnit(unit.Text, unit.AppearAt, unit.SpaceBefore, unitEnd));
                continue;
            }

            drafts[0] = drafts[0] with { SpaceBefore = unit.SpaceBefore };
            result.AddRange(UnitTiming.Distribute(unit.AppearAt, unitEnd, drafts));
        }

        return result;
    }

    private static TimeSpan ResolveYrcUnitEnd(YrcUnit unit, TimeSpan? nextAppearAt, TimeSpan lineEnd)
    {
        if (unit.Duration is { TotalMilliseconds: > 0 } duration)
        {
            return unit.AppearAt + duration;
        }

        return nextAppearAt ?? lineEnd;
    }

    private static IReadOnlyList<LyricUnit> CapUnits(IReadOnlyList<LyricUnit> units, string text)
    {
        if (units.Count <= MaxUnitsPerLine)
        {
            return units;
        }

        var kept = units.Take(MaxUnitsPerLine).ToList();
        var last = kept[^1];
        var overflow = new StringBuilder();
        for (var index = MaxUnitsPerLine; index < units.Count; index++)
        {
            if (units[index].SpaceBefore)
            {
                overflow.Append(' ');
            }

            overflow.Append(units[index].Text);
        }

        // Keep the full line readable; only the animation granularity is capped.
        kept[^1] = last with { Text = last.Text + overflow.ToString() };
        Trace.TraceWarning(
            $"Lyric line has {units.Count} units; merged the tail into {MaxUnitsPerLine} animatable units (\"{Preview(text)}\").");
        return kept;
    }

    private static string Preview(string text) =>
        text.Length <= 30 ? text : text[..30] + "…";

    private static string? FindTranslation(IReadOnlyList<TimedText> translations, TimeSpan start)
    {
        TimedText? best = null;
        var bestDistance = TimeSpan.MaxValue;

        foreach (var translation in translations)
        {
            var distance = (translation.Time - start).Duration();
            if (distance > TranslationWindow || distance >= bestDistance)
            {
                continue;
            }

            best = translation;
            bestDistance = distance;
        }

        return best?.Text;
    }
}
