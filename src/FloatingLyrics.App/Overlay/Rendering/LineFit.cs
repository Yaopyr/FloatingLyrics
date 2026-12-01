namespace FloatingLyrics.App.Overlay.Rendering;

/// <summary>
/// Pure decision for fitting an over-long lyric line into the configured
/// maximum width. The scale never enlarges a line and is bounded below so the
/// text stays legible.
/// </summary>
public static class LineFit
{
    /// <summary>
    /// Returns the font scale that brings <paramref name="measuredWidth"/> under
    /// <paramref name="maxWidth"/>. Unknown dimensions (non-positive width or no
    /// limit) leave the line at its natural size.
    /// </summary>
    public static double FitScale(double measuredWidth, double maxWidth, double minScale)
    {
        if (maxWidth <= 0 || measuredWidth <= 0)
        {
            return 1;
        }

        return Math.Clamp(maxWidth / measuredWidth, minScale, 1);
    }

    /// <summary>
    /// Returns the width the visible lyric may use. The configured maximum is
    /// the user's visible-width budget; the transparent window padding is
    /// excluded, but the padded surface still has to fit inside the monitor.
    /// </summary>
    public static double ContentLimit(double maxWidth, double monitorWidth, double paddingPixels)
    {
        if (maxWidth <= 0 || monitorWidth <= 0)
        {
            return maxWidth;
        }

        var paddedSurface = monitorWidth - paddingPixels * 2;
        return Math.Min(maxWidth, Math.Max(1.0, paddedSurface));
    }

    /// <summary>
    /// Returns the font size to use after one proportional rebuild still
    /// overflowed. The new size follows the small residual error instead of
    /// jumping straight to the absolute minimum, which made ordinary long
    /// lines unreadably small. It never enlarges the line and never drops below
    /// <paramref name="originalFontSize"/> times <paramref name="minScale"/>.
    /// </summary>
    public static double RefineFontSize(
        double currentFontSize,
        double originalFontSize,
        double measuredWidth,
        double maxWidth,
        double minScale)
    {
        if (maxWidth <= 0
            || measuredWidth <= 0
            || currentFontSize <= 0
            || originalFontSize <= 0)
        {
            return currentFontSize;
        }

        var floor = originalFontSize * minScale;
        if (currentFontSize <= floor)
        {
            return currentFontSize;
        }

        var target = currentFontSize * (maxWidth / measuredWidth);
        return Math.Clamp(target, floor, currentFontSize);
    }
}
