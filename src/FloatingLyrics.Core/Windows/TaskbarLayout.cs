using FloatingLyrics.Core.Placement;

namespace FloatingLyrics.Core.Windows;

public static class TaskbarLayout
{
    public const double DefaultGapDip = 6;

    public static bool IsHorizontal(PixelRect taskbar) => taskbar.Width > taskbar.Height;

    public static PixelRect? PlaceWidget(
        PixelRect taskbar,
        PixelRect trayNotify,
        double widgetWidthDip,
        double widgetHeightDip,
        double dpiScale,
        double gapDip = DefaultGapDip)
    {
        if (!IsHorizontal(taskbar) || widgetWidthDip <= 0 || widgetHeightDip <= 0 || dpiScale <= 0)
        {
            return null;
        }

        var width = Math.Round(widgetWidthDip * dpiScale, MidpointRounding.AwayFromZero);
        var height = Math.Round(widgetHeightDip * dpiScale, MidpointRounding.AwayFromZero);
        var right = trayNotify.X - gapDip * dpiScale;
        var y = taskbar.Y + (taskbar.Height - height) / 2;
        return new PixelRect(right - width, y, width, height);
    }

    public static double VisibleRatio(PixelRect taskbar, PixelRect screen)
    {
        var area = taskbar.Width * taskbar.Height;
        if (area <= 0)
        {
            return 0;
        }

        return taskbar.IntersectionArea(screen) / area;
    }
}
