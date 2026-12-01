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

    /// <summary>
    /// Stable per-line seed. A line is identified by its index plus start time
    /// so adjacent lines never share their glyph-size pattern; the splitmix/FNV
    /// hash keeps the value identical across runs and avoids
    /// <see cref="HashCode"/>'s randomized-per-process output.
    /// </summary>
    public static int SeedForLine(int lineIndex, long startTicks)
    {
        var hash = 2166136261u;
        hash = Mix(hash ^ unchecked((uint)lineIndex));
        hash = Mix(hash ^ unchecked((uint)startTicks));
        hash = Mix(hash ^ unchecked((uint)(startTicks >> 32)));
        return unchecked((int)hash);
    }

    public static double Factor(int seed, int index, double variation)
    {
        if (variation <= 0)
        {
            return 1;
        }

        var factor = 1 + (Unit(seed, index) * 2 - 1) * variation;
        return Math.Clamp(factor, 1 - variation, 1 + variation);
    }

    /// <summary>
    /// Deterministic unit value in [0, 1) for one (seed, index) pair. Shared by
    /// the size factor and the perspective pivot so both use one hash.
    /// </summary>
    public static double Unit(int seed, int index)
    {
        var hash = Mix(unchecked((uint)seed) ^ unchecked((uint)index * 0x9E3779B9u));

        // 24-bit mantissa keeps the unit value well inside double precision.
        return (hash >> 8) / (double)(1 << 24);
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
