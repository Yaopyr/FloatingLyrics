using System.Windows;
using FloatingLyrics.App.Overlay;
using FloatingLyrics.App.Overlay.Rendering;
using FloatingLyrics.App.Settings.Stage;
using FloatingLyrics.Core.Config;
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

    [Fact]
    public void HintInMonitor_MapsToMonitorLocalCoordinates()
    {
        // The second monitor starts at x = 1920; the hint is relative to that
        // monitor, not to the whole canvas.
        var monitor = new PixelRect(1920, 0, 1920, 1080);
        var anchor = new PixelRect(2100, 300, 816, 279);

        var hint = MonitorTopology.HintInMonitor(
            anchor,
            monitor,
            scale: 0.15,
            padding: 120,
            contentWidth: 576,
            contentHeight: 39.2);

        Assert.Equal((2100 + 120 - 1920) * 0.15, hint.X, 6);
        Assert.Equal((300 + 120) * 0.15, hint.Y, 6);
        Assert.Equal(576 * 0.15, hint.Width, 6);
        Assert.Equal(39.2 * 0.15, hint.Height, 6);
    }

    /// <summary>
    /// The view binds the hint inside each monitor border, so the hint has to be
    /// monitor-local. Adding the canvas box origin again shifts the second
    /// monitor's hint beyond its own border, where it is clipped away.
    /// </summary>
    [Fact]
    public void HintFor_TwoSideBySideMonitors_StaysInsideEachOwnMonitorBox()
    {
        var monitors = new[]
        {
            Monitor("\\\\.\\DISPLAY1", 0, 0, 1920, 1080, isPrimary: true),
            Monitor("\\\\.\\DISPLAY2", 1920, 0, 1920, 1080),
        };
        var boxes = MonitorTopology.Layout(monitors, canvasWidth: 600, canvasHeight: 200, padding: 8);
        var config = AppConfig.CreateDefault();

        for (var i = 0; i < monitors.Length; i++)
        {
            var box = boxes[i].Bounds;
            var hint = MonitorTopology.HintFor(monitors[i], box, config);

            Assert.True(hint.Width > 0 && hint.Height > 0, $"monitor {i} has no hint");
            Assert.True(hint.Left >= -Tolerance, $"monitor {i} hint {hint} starts left of its box");
            Assert.True(hint.Top >= -Tolerance, $"monitor {i} hint {hint} starts above its box");
            Assert.True(
                hint.Right <= box.Width + Tolerance,
                $"monitor {i} hint {hint} exceeds box width {box.Width}");
            Assert.True(
                hint.Bottom <= box.Height + Tolerance,
                $"monitor {i} hint {hint} exceeds box height {box.Height}");
        }
    }

    [Fact]
    public void HintFor_SingleCentredMonitor_StaysInsideTheMonitorBox()
    {
        var monitor = Monitor("\\\\.\\DISPLAY1", 0, 0, 1920, 1080, isPrimary: true);
        var box = Assert.Single(
            MonitorTopology.Layout(new[] { monitor }, canvasWidth: 600, canvasHeight: 200, padding: 0)).Bounds;

        var hint = MonitorTopology.HintFor(monitor, box, AppConfig.CreateDefault());

        Assert.True(hint.Width > 0 && hint.Height > 0);
        Assert.True(hint.Left >= -Tolerance);
        Assert.True(hint.Top >= -Tolerance);
        Assert.True(hint.Right <= box.Width + Tolerance);
        Assert.True(hint.Bottom <= box.Height + Tolerance);
    }

    [Fact]
    public void HintFor_UsesTheOverlayContentLimitInsteadOfTheRawRatio()
    {
        var monitor = Monitor("\\\\.\\DISPLAY1", 0, 0, 800, 600, isPrimary: true);
        var box = Assert.Single(
            MonitorTopology.Layout(new[] { monitor }, canvasWidth: 600, canvasHeight: 200, padding: 0)).Bounds;
        var config = AppConfig.CreateDefault();
        config.Layout.MaxWidthRatio = 1.0;

        var hint = MonitorTopology.HintFor(monitor, box, config);

        // An 800 px monitor with 120 DIP padding on each side leaves 560 px of
        // visible content, exactly like LinePreparation.Plan.
        var expectedContent = LineFit.ContentLimit(
            800,
            800,
            LinePreparation.PaddingPixels(dpiScale: 1.0));
        Assert.Equal(560, expectedContent, 6);
        Assert.Equal(expectedContent * (box.Width / 800), hint.Width, 6);
        Assert.True(hint.Width < box.Width);
    }

    [Fact]
    public void InsetHint_ShiftsTopLeftInsideTheBox()
    {
        var result = MonitorTopology.InsetHint(new Rect(0, 0, 40, 10), 100, 40, 1);

        Assert.Equal(new Rect(1, 1, 40, 10), result);
    }

    [Fact]
    public void InsetHint_ShiftsBottomRightInsideTheBox()
    {
        var result = MonitorTopology.InsetHint(new Rect(60, 30, 40, 10), 100, 40, 1);

        Assert.Equal(new Rect(59, 29, 40, 10), result);
    }

    [Fact]
    public void InsetHint_ClampsRectLargerThanTheBox()
    {
        var result = MonitorTopology.InsetHint(new Rect(0, 0, 200, 100), 100, 40, 1);

        Assert.Equal(new Rect(1, 1, 98, 38), result);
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
