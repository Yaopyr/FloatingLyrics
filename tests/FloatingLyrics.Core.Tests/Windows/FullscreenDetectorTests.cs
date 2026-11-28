using FloatingLyrics.Core.Placement;

namespace FloatingLyrics.Core.Windows;

public class FullscreenDetectorTests
{
    [Theory]
    [InlineData(false, false, false, false, 1920, 1080, true)]  // borderless fullscreen
    [InlineData(true, false, false, false, 1920, 1040, false)] // normal maximized
    [InlineData(false, false, false, false, 1900, 1080, false)] // does not cover fully
    [InlineData(false, true, false, false, 1920, 1080, false)]  // shell window
    [InlineData(false, false, true, false, 1920, 1080, false)]  // cloaked window
    [InlineData(false, false, false, true, 1920, 1080, false)]  // own window
    public void IsFullscreen_RequiresBorderlessFullCoverage(
        bool isZoomed,
        bool isShell,
        bool isCloaked,
        bool isOwn,
        double width,
        double height,
        bool expected)
    {
        var monitor = new PixelRect(0, 0, 1920, 1080);
        var foreground = new WindowInfo(new PixelRect(0, 0, width, height), isZoomed, isShell, isCloaked, isOwn);

        Assert.Equal(expected, FullscreenDetector.IsFullscreen(foreground, monitor));
    }

    [Fact]
    public void IsFullscreen_ReturnsFalse_WhenMonitorHasNoArea()
    {
        var monitor = new PixelRect(0, 0, 0, 0);
        var foreground = new WindowInfo(new PixelRect(0, 0, 0, 0), false, false, false, false);

        Assert.False(FullscreenDetector.IsFullscreen(foreground, monitor));
    }
}
