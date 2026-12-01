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
}
