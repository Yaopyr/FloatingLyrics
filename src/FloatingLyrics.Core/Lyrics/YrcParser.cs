using System.Globalization;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace FloatingLyrics.Core.Lyrics;

public static class YrcParser
{
    private const long MaxMilliseconds = 922_337_203_685_477L;

    private static readonly Regex LineHeaderPattern = new(
        @"^\[(\d+),(\d+)\]",
        RegexOptions.Compiled | RegexOptions.CultureInvariant);

    private static readonly Regex UnitPattern = new(
        @"\((\d+),(\d+),(\d+)\)",
        RegexOptions.Compiled | RegexOptions.CultureInvariant);

    /// <summary>
    /// Parses a mixed YRC document line by line: valid JSON object lines are
    /// skipped, <c>[start,duration]</c> text lines are parsed as word-timed
    /// lines, and any other non-empty line is treated as a genuine dirty line
    /// and rejects the whole document. A document that only holds signature
    /// JSON lines (or is blank) resolves to an empty result so the builder can
    /// fall back to line-timed lyrics.
    /// </summary>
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

        var lines = new List<YrcLine>();
        foreach (var rawLine in body.Split('\n'))
        {
            var line = rawLine.Trim();
            if (line.Length == 0)
            {
                continue;
            }

            if (line[0] == '{')
            {
                if (!TryValidateJsonLine(line))
                {
                    return null;
                }

                continue;
            }

            if (line[0] == '[')
            {
                var parsed = ParseTextLine(line);
                if (parsed is null)
                {
                    return null;
                }

                lines.Add(parsed);
                continue;
            }

            return null;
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
                // add a real space. The second number is the word duration in
                // milliseconds (not an end timestamp); zero/missing means no
                // explicit duration.
                var spaceBefore = units.Count > 0
                    && (pendingSpace || char.IsWhiteSpace(rawUnit[0]));
                var appearAt = TimeSpan.FromMilliseconds(appearAtMilliseconds);
                TimeSpan? duration = null;
                if (TryParseMilliseconds(match.Groups[2].Value, out var wordDurationMilliseconds)
                    && wordDurationMilliseconds > 0)
                {
                    duration = TimeSpan.FromMilliseconds(wordDurationMilliseconds);
                }

                units.Add(new YrcUnit(unitText, appearAt, spaceBefore, duration));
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

    /// <summary>
    /// A `{...}` line that parses as a JSON object is treated as a signature /
    /// credits row and skipped. The missing-or-numeric <c>t</c> tolerance in
    /// <see cref="TryReadTime"/> is deliberate: mixed YRC samples carry such
    /// metadata rows without a timestamp, and skipping them keeps them out of
    /// the timed timeline instead of rejecting the whole document as dirty.
    /// </summary>
    private static bool TryValidateJsonLine(string line)
    {
        try
        {
            using var document = JsonDocument.Parse(line);
            var root = document.RootElement;
            return root.ValueKind == JsonValueKind.Object && TryReadTime(root, out _);
        }
        catch (JsonException)
        {
            return false;
        }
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

    private static bool TryParseMilliseconds(string value, out long milliseconds) =>
        long.TryParse(value, NumberStyles.None, CultureInfo.InvariantCulture, out milliseconds)
        && milliseconds <= MaxMilliseconds;

    private static bool TryAddMilliseconds(long left, long right, out long result)
    {
        result = left + right;
        return result <= MaxMilliseconds;
    }
}
