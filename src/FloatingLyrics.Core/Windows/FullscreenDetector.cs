using FloatingLyrics.Core.Placement;

namespace FloatingLyrics.Core.Windows;

public static class FullscreenDetector
{
    private const double MinimumCoverage = 0.99;

    public static bool IsFullscreen(WindowInfo foreground, PixelRect monitorBounds)
    {
        var monitorArea = monitorBounds.Width * monitorBounds.Height;
        if (monitorArea <= 0)
        {
            return false;
        }

        if (foreground.IsZoomed || foreground.IsShellWindow || foreground.IsCloaked || foreground.IsOwnWindow)
        {
            return false;
        }

        var coverage = foreground.Bounds.IntersectionArea(monitorBounds) / monitorArea;
        return coverage >= MinimumCoverage;
    }
}
