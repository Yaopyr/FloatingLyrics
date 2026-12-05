using System.Windows;
using FloatingLyrics.App.Overlay;
using FloatingLyrics.App.Settings.Stage;
using FloatingLyrics.Core.Placement;

namespace FloatingLyrics.App.Tests.Settings;

/// <summary>
/// Pure geometry and enable-state tests for the monitor topology. The layout
/// keeps the real monitor proportions, centres the whole topology inside the
/// canvas and honours the padding, so the view only has to position borders.
/// </summary>
public class MonitorTopologyTests
{
    private const double Tolerance = 1e-6;

    [Fact]
    public void Layout_TwoMonitorsSideBySide_KeepsRealProportionsAndDoesNotOverlap()
    {
        var monitors = new[]
        {
            Monitor("\\\\.\\DISPLAY1", 0, 0, 1920, 1080, isPrimary: true),
            Monitor("\\\\.\\DISPLAY2", 1920, 0, 1920, 1080),
        };

        var boxes = MonitorTopology.Layout(monitors, canvasWidth: 600, canvasHeight: 200, padding: 8);

        Assert.Equal(2, boxes.Count);
        Assert.True(boxes[0].IsPrimary);
        Assert.False(boxes[1].IsPrimary);

        foreach (var box in boxes)
        {
            Assert.Equal(16.0 / 9.0, box.Bounds.Width / box.Bounds.Height, 6);
            Assert.True(box.Bounds.Left >= 8 - Tolerance);
            Assert.True(box.Bounds.Top >= 8 - Tolerance);
            Assert.True(box.Bounds.Right <= 600 - 8 + Tolerance);
            Assert.True(box.Bounds.Bottom <= 200 - 8 + Tolerance);
        }

        // Adjacent monitors touch at their shared edge; what matters is that
        // their overlap has no area.
        AssertNoAreaOverlap(boxes[0].Bounds, boxes[1].Bounds);
        Assert.Equal(boxes[0].Bounds.Height, boxes[1].Bounds.Height, 6);

        // The whole topology is centred: the slack on both sides is the same.
        var leftSlack = boxes.Min(box => box.Bounds.Left) - 8;
        var rightSlack = 600 - 8 - boxes.Max(box => box.Bounds.Right);
        var topSlack = boxes.Min(box => box.Bounds.Top) - 8;
        var bottomSlack = 200 - 8 - boxes.Max(box => box.Bounds.Bottom);
        Assert.Equal(leftSlack, rightSlack, 6);
        Assert.Equal(topSlack, bottomSlack, 6);
    }

    [Fact]
    public void Layout_SingleMonitor_IsCentredInTheCanvas()
    {
        var monitors = new[] { Monitor("\\\\.\\DISPLAY1", 0, 0, 1920, 1080, isPrimary: true) };

        var box = Assert.Single(MonitorTopology.Layout(monitors, canvasWidth: 600, canvasHeight: 200, padding: 0)).Bounds;

        Assert.Equal(16.0 / 9.0, box.Width / box.Height, 6);
        Assert.Equal((600 - box.Width) / 2, box.Left, 6);
        Assert.Equal((200 - box.Height) / 2, box.Top, 6);
    }

    [Fact]
    public void Layout_HonoursThePadding()
    {
        var monitors = new[]
        {
            Monitor("\\\\.\\DISPLAY1", 0, 0, 1920, 1080, isPrimary: true),
            Monitor("\\\\.\\DISPLAY2", 1920, 0, 1920, 1080),
        };

        var padded = MonitorTopology.Layout(monitors, canvasWidth: 600, canvasHeight: 200, padding: 24);
        var unpadded = MonitorTopology.Layout(monitors, canvasWidth: 600, canvasHeight: 200, padding: 0);

        Assert.All(padded, box =>
        {
            Assert.True(box.Bounds.Left >= 24 - Tolerance);
            Assert.True(box.Bounds.Top >= 24 - Tolerance);
            Assert.True(box.Bounds.Right <= 600 - 24 + Tolerance);
            Assert.True(box.Bounds.Bottom <= 200 - 24 + Tolerance);
        });

        // More padding leaves less room, so every monitor is drawn smaller.
        Assert.True(padded[0].Bounds.Width < unpadded[0].Bounds.Width);
    }

    [Fact]
    public void Layout_WhenTheTopologyChanges_RecomputesFromTheNewMonitorList()
    {
        var before = new[]
        {
            Monitor("\\\\.\\DISPLAY1", 0, 0, 1920, 1080, isPrimary: true),
            Monitor("\\\\.\\DISPLAY2", 1920, 0, 1920, 1080),
        };

        // Same primary plus a 4:3 secondary at the same offset: the topology is
        // narrower, so both the scale and the second monitor's aspect change.
        var after = new[]
        {
            Monitor("\\\\.\\DISPLAY1", 0, 0, 1920, 1080, isPrimary: true),
            Monitor("\\\\.\\DISPLAY3", 1920, 0, 1280, 960),
        };

        var beforeBoxes = MonitorTopology.Layout(before, canvasWidth: 600, canvasHeight: 200, padding: 8);
        var afterBoxes = MonitorTopology.Layout(after, canvasWidth: 600, canvasHeight: 200, padding: 8);

        Assert.Equal(2, afterBoxes.Count);
        Assert.Equal(4.0 / 3.0, afterBoxes[1].Bounds.Width / afterBoxes[1].Bounds.Height, 6);
        Assert.NotEqual(beforeBoxes[0].Bounds.Width, afterBoxes[0].Bounds.Width);
        Assert.NotEqual(beforeBoxes[1].Bounds.Width, afterBoxes[1].Bounds.Width);
        AssertNoAreaOverlap(afterBoxes[0].Bounds, afterBoxes[1].Bounds);
    }

    [Fact]
    public void EnabledMonitors_EmptyConfiguration_EnablesEveryMonitor()
    {
        var monitors = new[]
        {
            Monitor("\\\\.\\DISPLAY1", 0, 0, 1920, 1080, isPrimary: true),
            Monitor("\\\\.\\DISPLAY2", 1920, 0, 1920, 1080),
        };

        var enabled = MonitorTopology.EnabledMonitors(monitors, Array.Empty<string>());

        Assert.Equal(2, enabled.Count);
        Assert.Same(monitors[0], enabled[0]);
        Assert.Same(monitors[1], enabled[1]);
    }

    [Fact]
    public void EnabledMonitors_ConfiguredSubset_OnlyEnablesTheListedMonitors()
    {
        var monitors = new[]
        {
            Monitor("\\\\.\\DISPLAY1", 0, 0, 1920, 1080, isPrimary: true),
            Monitor("\\\\.\\DISPLAY2", 1920, 0, 1920, 1080),
        };

        var enabled = MonitorTopology.EnabledMonitors(monitors, new[] { "\\\\.\\display2" });

        var monitor = Assert.Single(enabled);
        Assert.Equal("\\\\.\\DISPLAY2", monitor.Id);

        // Stale ids (a monitor that is no longer attached) fall back to all,
        // matching the overlay's behaviour instead of hiding every monitor.
        Assert.Equal(2, MonitorTopology.EnabledMonitors(monitors, new[] { "\\\\.\\DISPLAY9" }).Count);
    }

    [Fact]
    public void Toggle_DisablesTheClickedMonitorAndStoresTheRemainingIds()
    {
        var monitors = new[]
        {
            Monitor("\\\\.\\DISPLAY1", 0, 0, 1920, 1080, isPrimary: true),
            Monitor("\\\\.\\DISPLAY2", 1920, 0, 1920, 1080),
        };

        var next = MonitorTopology.Toggle(monitors, Array.Empty<string>(), "\\\\.\\DISPLAY1");

        Assert.Equal(new[] { "\\\\.\\DISPLAY2" }, next);
    }

    [Fact]
    public void Toggle_EnablingEveryMonitorAgain_StoresTheEmptyAllEnabledList()
    {
        var monitors = new[]
        {
            Monitor("\\\\.\\DISPLAY1", 0, 0, 1920, 1080, isPrimary: true),
            Monitor("\\\\.\\DISPLAY2", 1920, 0, 1920, 1080),
        };

        var next = MonitorTopology.Toggle(monitors, new[] { "\\\\.\\DISPLAY2" }, "\\\\.\\DISPLAY1");

        Assert.Empty(next);
    }

    [Fact]
    public void Toggle_TheOnlyMonitorStaysEnabled()
    {
        var monitors = new[] { Monitor("\\\\.\\DISPLAY1", 0, 0, 1920, 1080, isPrimary: true) };

        // "No monitor selected" means "all monitors", so a single monitor can
        // never be turned off; the canonical all-enabled list is empty.
        var next = MonitorTopology.Toggle(monitors, Array.Empty<string>(), "\\\\.\\DISPLAY1");

        Assert.Empty(next);
    }

    // WPF's Rect.IntersectsWith treats touching edges as an intersection, so
    // check the intersected area instead.
    private static void AssertNoAreaOverlap(Rect first, Rect second)
    {
        var overlap = Rect.Intersect(first, second);
        Assert.True(
            overlap.IsEmpty || overlap.Width <= Tolerance || overlap.Height <= Tolerance,
            $"Expected no overlapping area, got {overlap}.");
    }

    private static MonitorInfo Monitor(
        string id,
        double x,
        double y,
        double width,
        double height,
        bool isPrimary = false)
    {
        var bounds = new PixelRect(x, y, width, height);
        return new MonitorInfo(id, bounds, bounds, DpiScale: 1.0, isPrimary);
    }
}
