using System.Globalization;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace FloatingLyrics.Core.Lyrics;

public static class YrcParser
{
    private const long MaxMilliseconds = 922_337_203_685_477L;
    private const long LastJsonLineDurationMilliseconds = 4_000L;

    private static readonly Regex LineHeaderPattern = new(
        @"^\[(\d+),(\d+)\]",
        RegexOptions.Compiled | RegexOptions.CultureInvariant);

    private static readonly Regex UnitPattern = new(
        @"\((\d+),(\d+),(\d+)\)",
        RegexOptions.Compiled | RegexOptions.CultureInvariant);

    public static IReadOnlyList<YrcLine>? TryParse(string? content)
    {
        if (string.IsNullOrWhiteSpace(content))
        {
            return Array.Empty<YrcLine>();
        }

        var body = content.TrimStart('\uFEFF').TrimStart();
        if (body.Length == 0)
        {
            return Array.Empty<YrcLine>();
        }

        return body[0] == '{' ? TryParseJsonLines(body) : TryParseTextLines(body);
    }

    private static IReadOnlyList<YrcLine>? TryParseTextLines(string content)
    {
        var lines = new List<YrcLine>();
        foreach (var rawLine in content.Split('\n'))
        {
            var line = rawLine.Trim();
            if (line.Length == 0)
            {
                continue;
            }

            var parsed = ParseTextLine(line);
            if (parsed is null)
            {
                return null;
            }

            lines.Add(parsed);
        }

        return lines;
    }

    private static YrcLine? ParseTextLine(string line)
    {
        var header = LineHeaderPattern.Match(line);
        if (!header.Success)
        {
            return null;
        }

        if (!TryParseMilliseconds(header.Groups[1].Value, out var startMilliseconds)
            || !TryParseMilliseconds(header.Groups[2].Value, out var durationMilliseconds)
            || !TryAddMilliseconds(startMilliseconds, durationMilliseconds, out var endMilliseconds))
        {
            return null;
        }

        var start = TimeSpan.FromMilliseconds(startMilliseconds);
        var rest = line[header.Length..];

        var unitMatches = UnitPattern.Matches(rest);
        var units = new List<YrcUnit>();
        var text = new StringBuilder();
        var pendingSpace = false;

        if (unitMatches.Count == 0)
        {
            text.Append(rest.Trim());
        }
        else
        {
            var prefixRaw = rest[..unitMatches[0].Index];
            var prefix = prefixRaw.Trim();
            if (prefix.Length > 0)
            {
                units.Add(new YrcUnit(prefix, start));
                text.Append(prefix);
                pendingSpace = char.IsWhiteSpace(prefixRaw[^1]);
            }

            for (var i = 0; i < unitMatches.Count; i++)
            {
                var match = unitMatches[i];
                var segmentEnd = i + 1 < unitMatches.Count ? unitMatches[i + 1].Index : rest.Length;
                var rawUnit = rest[(match.Index + match.Length)..segmentEnd];
                var unitText = rawUnit.Trim();
                if (unitText.Length == 0)
                {
                    // The segment may only carry the word separator.
                    pendingSpace |= rawUnit.Length > 0;
                    continue;
                }

                if (!TryParseMilliseconds(match.Groups[1].Value, out var appearAtMilliseconds))
                {
                    return null;
                }

                // NetEase YRC keeps the word gap at the end of the previous
                // segment ("Hello "), and trimming it would glue English words
                // together. Carry the gap into the unit so the line layout can
                // add a real space.
                var spaceBefore = units.Count > 0
                    && (pendingSpace || char.IsWhiteSpace(rawUnit[0]));
                var appearAt = TimeSpan.FromMilliseconds(appearAtMilliseconds);
                units.Add(new YrcUnit(unitText, appearAt, spaceBefore));
                if (spaceBefore)
                {
                    text.Append(' ');
                }

                text.Append(unitText);
                pendingSpace = char.IsWhiteSpace(rawUnit[^1]);
            }
        }

        return new YrcLine(start, TimeSpan.FromMilliseconds(endMilliseconds), text.ToString(), units);
    }

    private static IReadOnlyList<YrcLine>? TryParseJsonLines(string content)
    {
        var entries = new List<(long Start, string Text)>();

        foreach (var rawLine in content.Split('\n'))
        {
            var line = rawLine.Trim();
            if (line.Length == 0)
            {
                continue;
            }

            try
            {
                using var document = JsonDocument.Parse(line);
                var root = document.RootElement;
                if (root.ValueKind != JsonValueKind.Object || !TryReadTime(root, out var startMilliseconds))
                {
                    return null;
                }

                entries.Add((startMilliseconds, ReadText(root)));
            }
            catch (JsonException)
            {
                return null;
            }
        }

        var lines = new List<YrcLine>(entries.Count);
        for (var i = 0; i < entries.Count; i++)
        {
            var start = entries[i].Start;
            long end;
            if (i + 1 < entries.Count)
            {
                end = entries[i + 1].Start;
            }
            else if (!TryAddMilliseconds(start, LastJsonLineDurationMilliseconds, out end))
            {
                return null;
            }

            lines.Add(new YrcLine(
                TimeSpan.FromMilliseconds(start),
                TimeSpan.FromMilliseconds(end),
                entries[i].Text,
                Array.Empty<YrcUnit>()));
        }

        return lines;
    }

    private static bool TryReadTime(JsonElement root, out long milliseconds)
    {
        if (!root.TryGetProperty("t", out var time) || time.ValueKind != JsonValueKind.Number)
        {
            milliseconds = 0L;
            return true;
        }

        return time.TryGetInt64(out milliseconds) && milliseconds >= 0 && milliseconds <= MaxMilliseconds;
    }

    private static string ReadText(JsonElement root)
    {
        if (!root.TryGetProperty("c", out var content) || content.ValueKind != JsonValueKind.Array)
        {
            return string.Empty;
        }

        var builder = new StringBuilder();
        foreach (var item in content.EnumerateArray())
        {
            if (item.ValueKind == JsonValueKind.Object
                && item.TryGetProperty("tx", out var text)
                && text.ValueKind == JsonValueKind.String)
            {
                builder.Append(text.GetString());
            }
        }

        return builder.ToString();
    }

    private static bool TryParseMilliseconds(string value, out long milliseconds) =>
        long.TryParse(value, NumberStyles.None, CultureInfo.InvariantCulture, out milliseconds)
        && milliseconds <= MaxMilliseconds;

    private static bool TryAddMilliseconds(long left, long right, out long result)
    {
        result = left + right;
        return result <= MaxMilliseconds;
    }
}
