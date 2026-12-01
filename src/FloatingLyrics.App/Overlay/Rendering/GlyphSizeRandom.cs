namespace FloatingLyrics.App.Overlay.Rendering;

/// <summary>
/// Deterministic per-glyph size factors. A glyph is identified by the line's
/// stable seed plus its index inside the line, so relayouts of the same line
/// keep the same size pattern without allocating a <see cref="Random"/>.
/// </summary>
public static class GlyphSizeRandom
{
    private const double Step = 0.05;

    private const double MinFontSize = 8;

    private const double MaxFontSize = 200;

    /// <summary>
    /// Final DIP font size for one glyph: clamped to the legible range and
    /// quantized to 0.05 so the value doubles as a stable bitmap cache key.
    /// </summary>
    public static double QuantizeFontSize(double fontSize) =>
        Math.Clamp(Math.Round(fontSize / Step) * Step, MinFontSize, MaxFontSize);

    public static double Factor(int seed, int index, double variation)
    {
        if (variation <= 0)
        {
            return 1;
        }

        var hash = Mix(unchecked((uint)seed) ^ unchecked((uint)index * 0x9E3779B9u));
        // 24-bit mantissa keeps the unit value well inside double precision.
        var u = (hash >> 8) / (double)(1 << 24) * 2 - 1;
        var factor = 1 + u * variation;
        var quantized = Math.Round(factor / Step) * Step;
        return Math.Clamp(quantized, 1 - variation, 1 + variation);
    }

    // splitmix-style integer avalanche: cheap, allocation-free and stable
    // across runtimes.
    private static uint Mix(uint value)
    {
        value ^= value >> 16;
        value *= 0x7FEB352Du;
        value ^= value >> 15;
        value *= 0x846CA68Bu;
        value ^= value >> 16;
        return value;
    }
}
