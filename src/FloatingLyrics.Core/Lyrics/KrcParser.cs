using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;

namespace FloatingLyrics.Core.Lyrics;

/// <summary>
/// Parses a decrypted KuGou KRC document into the shared word-timed line model.
/// Metadata lines (<c>[ti:…]</c>, <c>[ar:…]</c>, <c>[by:…]</c>, <c>[offset:…]</c>,
/// <c>[language:…]</c>, …) are skipped; timed lines look like
/// <c>[lineStart,lineDuration]&lt;relOffset,wordDuration,0&gt;字…</c>. A unit's
/// absolute start is the line start plus its relative offset. The <c>offset</c>
/// metadata entry is ignored: KRC times are already absolute milliseconds.
/// A document that only holds metadata (or is blank) resolves to an empty result
/// so the builder can fall back to line-timed lyrics; a genuine dirty line
/// rejects the whole document, matching the YRC parser policy.
/// </summary>
public static class KrcParser
{
    private const long MaxMilliseconds = 922_337_203_685_477L;

    private static readonly Regex LineHeaderPattern = new(
        @"^\[(\d+),(\d+)\]",
        RegexOptions.Compiled | RegexOptions.CultureInvariant);

    private static readonly Regex UnitPattern = new(
        @"<(\d+),(\d+),(\d+)>",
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

        var lines = new List<YrcLine>();
        foreach (var rawLine in body.Split('\n'))
        {
            var line = rawLine.Trim();
            if (line.Length == 0)
            {
                continue;
            }

            if (line[0] != '[')
            {
                return null;
            }

            if (IsMetadataLine(line))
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

    private static bool IsMetadataLine(string line)
    {
        var close = line.IndexOf(']');
        if (close <= 1)
        {
            return false;
        }

        // Metadata entries carry a colon inside the bracket: [ti:…], [ar:…],
        // [offset:0], [language:…], [00:01.27] (plain LRC timestamp) …
        return line[1..close].Contains(':');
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
                    pendingSpace |= rawUnit.Length > 0;
                    continue;
                }

                if (!TryParseMilliseconds(match.Groups[1].Value, out var relativeOffset)
                    || !TryAddMilliseconds(startMilliseconds, relativeOffset, out var appearAtMilliseconds)
                    || !TryParseMilliseconds(match.Groups[2].Value, out var wordDurationMilliseconds))
                {
                    return null;
                }

                // KRC offsets are relative to the line start; convert them to
                // absolute milliseconds so the shared builder path is unchanged.
                var spaceBefore = units.Count > 0
                    && (pendingSpace || char.IsWhiteSpace(rawUnit[0]));
                var appearAt = TimeSpan.FromMilliseconds(appearAtMilliseconds);
                TimeSpan? duration = wordDurationMilliseconds > 0
                    ? TimeSpan.FromMilliseconds(wordDurationMilliseconds)
                    : null;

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

    private static bool TryParseMilliseconds(string value, out long milliseconds) =>
        long.TryParse(value, NumberStyles.None, CultureInfo.InvariantCulture, out milliseconds)
        && milliseconds <= MaxMilliseconds;

    private static bool TryAddMilliseconds(long left, long right, out long result)
    {
        result = left + right;
        return result <= MaxMilliseconds;
    }
}
