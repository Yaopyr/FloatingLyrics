namespace FloatingLyrics.Core.Placement;

public class PlacementEngineTests
{
    [Fact]
    public void Place_StaysInsideWorkArea_AndAvoidsOccupied()
    {
        var area = new PixelRect(0, 0, 1920, 1040);
        var occupied = new[] { new PixelRect(400, 300, 500, 120) };
        var options = new PlacementOptions(Margin: 48, Gap: 24);
        var random = new Random(1234);
        for (var i = 0; i < 200; i++)
        {
            var rect = PlacementEngine.Place(300, 80, new[] { area }, occupied, options, random);
            Assert.InRange(rect.X, 48, 1920 - 48 - 300);
            Assert.InRange(rect.Y, 48, 1040 - 48 - 80);
            Assert.False(rect.Inflate(24).IntersectsWith(occupied[0]));
        }
    }

    [Fact]
    public void Place_OversizedLine_ClampsToAvailableWidth()
    {
        var area = new PixelRect(0, 0, 800, 600);
        var rect = PlacementEngine.Place(5000, 80, new[] { area }, Array.Empty<PixelRect>(), new PlacementOptions(20, 10), new Random(1));
        Assert.True(rect.Width <= 760);
        Assert.True(rect.Right <= 800);
    }

    [Fact]
    public void Place_ThrowsOnNoWorkAreas()
    {
        Assert.Throws<ArgumentException>(() =>
            PlacementEngine.Place(100, 40, Array.Empty<PixelRect>(), Array.Empty<PixelRect>(), new PlacementOptions(10, 5), new Random(1)));
    }

    [Fact]
    public void Place_MarginLargerThanScreen_StillInBounds()
    {
        var area = new PixelRect(0, 0, 200, 100);
        var rect = PlacementEngine.Place(300, 50, new[] { area }, Array.Empty<PixelRect>(), new PlacementOptions(500, 5), new Random(7));

        Assert.True(rect.X >= 0);
        Assert.True(rect.Y >= 0);
        Assert.True(rect.Right <= 200);
        Assert.True(rect.Bottom <= 100);
    }

    [Fact]
    public void Place_MultiMonitor_ReturnsRectInsideOneArea()
    {
        var areas = new[]
        {
            new PixelRect(0, 0, 1920, 1040),
            new PixelRect(1920, 0, 1280, 984),
        };
        var random = new Random(99);
        for (var i = 0; i < 100; i++)
        {
            var rect = PlacementEngine.Place(300, 80, areas, Array.Empty<PixelRect>(), new PlacementOptions(16, 8), random);

            Assert.Contains(areas, area =>
                rect.X >= area.X &&
                rect.Y >= area.Y &&
                rect.Right <= area.Right &&
                rect.Bottom <= area.Bottom);
        }
    }

    [Fact]
    public void Place_WhenAllCandidatesOverlap_ReturnsInBoundsBestEffort()
    {
        var area = new PixelRect(0, 0, 640, 480);
        var occupied = new[] { new PixelRect(0, 0, 640, 480) };
        var rect = PlacementEngine.Place(200, 60, new[] { area }, occupied, new PlacementOptions(10, 5), new Random(3));

        Assert.True(rect.X >= 0);
        Assert.True(rect.Y >= 0);
        Assert.True(rect.Right <= 640);
        Assert.True(rect.Bottom <= 480);
    }
}
