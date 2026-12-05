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

            units.Add(new LyricUnit(
                text.Substring(offset, length),
                TimeSpan.FromMilliseconds(index * LinePreparation.PreviewUnitIntervalMs),
                false));
            offset += length;
        }

        return new LyricLine(TimeSpan.Zero, TimeSpan.FromSeconds(5), text, translation, units);
    }
}
