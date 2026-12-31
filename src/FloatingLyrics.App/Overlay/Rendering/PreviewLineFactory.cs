using FloatingLyrics.Core.Lyrics;

namespace FloatingLyrics.App.Overlay.Rendering;

/// <summary>
/// Builds the synthetic line used by the preview command and the settings stage
/// when no real playback is available. The text is split into 3-5 units so the
/// preview still shows a per-unit pop.
/// </summary>
internal static class PreviewLineFactory
{
    internal static LyricLine Create(string text, string? translation)
    {
        var lineEnd = TimeSpan.FromSeconds(5);
        var unitCount = Math.Clamp((int)Math.Ceiling(text.Length / 2.0), 3, 5);
        unitCount = Math.Min(unitCount, text.Length);

        var units = new List<LyricUnit>(unitCount);
        var baseLength = text.Length / unitCount;
        var remainder = text.Length % unitCount;
        var offset = 0;
        for (var index = 0; index < unitCount; index++)
        {
            var length = baseLength + (index < remainder ? 1 : 0);
            if (length <= 0)
            {
                continue;
            }

            var appearAt = TimeSpan.FromMilliseconds(index * LinePreparation.PreviewUnitIntervalMs);
            var end = index + 1 < unitCount
                ? TimeSpan.FromMilliseconds((index + 1) * LinePreparation.PreviewUnitIntervalMs)
                : lineEnd;
            units.Add(new LyricUnit(text.Substring(offset, length), appearAt, false, end));
            offset += length;
        }

        return new LyricLine(TimeSpan.Zero, lineEnd, text, translation, units);
    }
}
