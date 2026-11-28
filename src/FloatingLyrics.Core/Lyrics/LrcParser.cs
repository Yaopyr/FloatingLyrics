using System.Globalization;
using System.Text.RegularExpressions;

namespace FloatingLyrics.Core.Lyrics;

public static class LrcParser
{
    private static readonly Regex TimestampPattern = new(
        @"\[(\d{1,3}):(\d{1,2})(?:[.:](\d{1,3}))?\]",
        RegexOptions.Compiled | RegexOptions.CultureInvariant);

    public static IReadOnlyList<TimedText> Parse(string? content)
    {
        if (string.IsNullOrWhiteSpace(content))
        {
            return Array.Empty<TimedText>();
        }

        var result = new List<TimedText>();
        foreach (var rawLine in content.Split('\n'))
        {
            var line = rawLine.TrimEnd('\r');
            var matches = TimestampPattern.Matches(line);
            if (matches.Count == 0)
            {
                continue;
            }

            var last = matches[^1];
            var text = line[(last.Index + last.Length)..].Trim();
            if (text.Length == 0)
            {
                continue;
            }

            foreach (Match match in matches)
            {
                result.Add(new TimedText(ParseTimestamp(match), text));
            }
        }

        return result.OrderBy(line => line.Time).ToList();
    }

    private static TimeSpan ParseTimestamp(Match match)
    {
        var minutes = int.Parse(match.Groups[1].Value, CultureInfo.InvariantCulture);
        var seconds = int.Parse(match.Groups[2].Value, CultureInfo.InvariantCulture);

        var milliseconds = 0;
        if (match.Groups[3].Success)
        {
            var fraction = match.Groups[3].Value;
            var value = int.Parse(fraction, CultureInfo.InvariantCulture);
            milliseconds = fraction.Length switch
            {
                1 => value * 100,
                2 => value * 10,
                _ => value,
            };
        }

        return TimeSpan.FromMilliseconds(minutes * 60_000L + seconds * 1_000L + milliseconds);
    }
}
