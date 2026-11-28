using FloatingLyrics.Core.Placement;

namespace FloatingLyrics.Core.Windows;

public class TaskbarLayoutTests
{
    [Fact]
    public void PlaceWidget_BottomTaskbar_SitsLeftOfTray()
    {
        var taskbar = new PixelRect(0, 1104, 2048, 48);
        var tray = new PixelRect(1603, 1104, 445, 48);

        var rect = TaskbarLayout.PlaceWidget(taskbar, tray, 152, 36, 1.0);

        Assert.Equal(new PixelRect(1445, 1110, 152, 36), rect);
    }

    [Fact]
    public void PlaceWidget_ScalesWithDpi_AndCentersVertically()
    {
        var rect = TaskbarLayout.PlaceWidget(
            new PixelRect(0, 0, 1920, 72), new PixelRect(1600, 0, 320, 72), 152, 36, 1.5);
        Assert.NotNull(rect);
        Assert.Equal(1600 - 9 - 228, rect!.Value.X);
        Assert.Equal((72 - 54) / 2.0, rect.Value.Y);
        Assert.Equal(228, rect.Value.Width);
        Assert.Equal(54, rect.Value.Height);
    }

    [Fact]
    public void PlaceWidget_VerticalTaskbar_ReturnsNull()
    {
        Assert.Null(TaskbarLayout.PlaceWidget(
            new PixelRect(0, 0, 48, 1080), new PixelRect(0, 900, 48, 180), 152, 36, 1.0));
    }

    [Fact]
    public void VisibleRatio_UsesIntersectionArea()
    {
        var taskbar = new PixelRect(0, 1104, 2048, 48);
        Assert.Equal(1.0, TaskbarLayout.VisibleRatio(taskbar, new PixelRect(0, 0, 2048, 1152)), 3);
        Assert.Equal(0.25, TaskbarLayout.VisibleRatio(taskbar, new PixelRect(0, 0, 2048, 1116)), 3);
        Assert.Equal(0, TaskbarLayout.VisibleRatio(new PixelRect(0, 0, 0, 0), new PixelRect(0, 0, 2048, 1152)));
    }
}
