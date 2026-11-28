using System.Globalization;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace FloatingLyrics.Core.Lyrics;

public static class YrcParser
{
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

        var start = TimeSpan.FromMilliseconds(ParseMilliseconds(header.Groups[1].Value));
        var duration = TimeSpan.FromMilliseconds(ParseMilliseconds(header.Groups[2].Value));
        var rest = line[header.Length..];

        var unitMatches = UnitPattern.Matches(rest);
        var units = new List<YrcUnit>();
        var text = new StringBuilder();

        if (unitMatches.Count == 0)
        {
            text.Append(rest.Trim());
        }
        else
        {
            var prefix = rest[..unitMatches[0].Index].Trim();
            if (prefix.Length > 0)
            {
                units.Add(new YrcUnit(prefix, start));
                text.Append(prefix);
            }

            for (var i = 0; i < unitMatches.Count; i++)
            {
                var match = unitMatches[i];
                var segmentEnd = i + 1 < unitMatches.Count ? unitMatches[i + 1].Index : rest.Length;
                var unitText = rest[(match.Index + match.Length)..segmentEnd].Trim();
                if (unitText.Length == 0)
                {
                    continue;
                }

                var appearAt = TimeSpan.FromMilliseconds(ParseMilliseconds(match.Groups[1].Value));
                units.Add(new YrcUnit(unitText, appearAt));
                text.Append(unitText);
            }
        }

        return new YrcLine(start, start + duration, text.ToString(), units);
    }

    private static IReadOnlyList<YrcLine>? TryParseJsonLines(string content)
    {
        var entries = new List<(TimeSpan Start, string Text)>();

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
                if (root.ValueKind != JsonValueKind.Object)
                {
                    return null;
                }

                entries.Add((TimeSpan.FromMilliseconds(ReadTime(root)), ReadText(root)));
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
            var end = i + 1 < entries.Count ? entries[i + 1].Start : start + TimeSpan.FromSeconds(4);
            lines.Add(new YrcLine(start, end, entries[i].Text, Array.Empty<YrcUnit>()));
        }

        return lines;
    }

    private static long ReadTime(JsonElement root)
    {
        return root.TryGetProperty("t", out var time)
               && time.ValueKind == JsonValueKind.Number
               && time.TryGetInt64(out var value)
            ? value
            : 0L;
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

    private static long ParseMilliseconds(string value) =>
        long.Parse(value, CultureInfo.InvariantCulture);
}
