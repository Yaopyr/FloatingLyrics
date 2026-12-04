namespace FloatingLyrics.App.Overlay.Rendering;

/// <summary>
/// Pure math that turns music energy into glyph scale factors, line pulse and the
/// window scale limit. All inputs are clamped so callers may pass raw analyzer output.
/// </summary>
public static class MusicReactiveMapping
{
    public const double MaxIntensity = 0.3;

    public static double GlyphEnergy(double level, double punch) =>
        Math.Clamp(level * 0.6 + punch * 0.4, 0, 1);

    public static double GlyphScaleFactor(double energy, double intensity) =>
        1 + Math.Clamp(intensity, 0, MaxIntensity) * (2 * Math.Clamp(energy, 0, 1) - 1);

    public static double LinePulse(double level, double punch) =>
        Math.Clamp(level * 0.35 + punch * 0.65, 0, 1);

    public static double LineScale(double pulse, double intensity, double maxLineScale) =>
        Math.Clamp(
            1 + Math.Clamp(intensity, 0, MaxIntensity) * Math.Clamp(pulse, 0, 1),
            1,
            Math.Max(1, maxLineScale));

    public static double ScaleLimit(
        double contentWidthDip,
        double contentHeightDip,
        double windowPaddingDip) =>
        Math.Clamp(
            1 + 2 * windowPaddingDip * 0.8 / Math.Max(1, Math.Max(contentWidthDip, contentHeightDip)),
            1,
            1.3);
}
