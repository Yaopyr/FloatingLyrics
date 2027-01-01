using System.Windows;
using System.Windows.Threading;
using FloatingLyrics.App.Cover;
using FloatingLyrics.App.Settings.Stage;
using FloatingLyrics.Core.Cover;
using Point = System.Windows.Point;

namespace FloatingLyrics.App.Tests.Settings;

/// <summary>
/// The stage view's lifecycle around the <see cref="WriteableBitmap"/> and the
/// <see cref="StageRenderer"/>: a resize recreates the pair exactly once, a
/// burst of configuration changes is throttled to a leading plus one trailing
/// rebuild, and Dispose detaches the handlers so a later size change is inert.
/// </summary>
public class StageViewTests
{
    [StaFact]
    public void BurstOfRefreshes_ThrottlesToLeadingPlusTrailing() => WpfTestHost.Run(() =>
    {
        const int burst = 10;

        var view = new StageView();
        try
        {
            Arrange(view, 640, 360);
            Assert.True(view.HasRenderer);

            var before = view.RebuildCount;
            for (var i = 0; i < burst; i++)
            {
                view.Refresh();
            }

            // The first tick is visible immediately (leading edge); the rest of
            // the burst is collapsed into one pending trailing rebuild.
            Assert.Equal(before + 1, view.RebuildCount);

            Pump(TimeSpan.FromMilliseconds(350));

            var total = view.RebuildCount - before;
            Assert.True(total >= 2, $"Expected a leading and a trailing rebuild, saw {total}.");
            Assert.True(total < burst, $"Expected fewer than {burst} rebuilds, saw {total}.");
            Assert.Equal(before + 2, view.RebuildCount);
        }
        finally
        {
            view.Dispose();
        }
    });

    [StaFact]
    public void SizeChanges_RecreateTheRendererOnceEach() => WpfTestHost.Run(() =>
    {
        var view = new StageView();
        try
        {
            Arrange(view, 640, 360);
            Assert.True(view.HasRenderer);
            var first = view.RendererGeneration;
            Assert.True(first >= 1);
            Assert.True(view.StagePixelWidth > 0);
            Assert.True(view.StagePixelHeight > 0);

            Arrange(view, 900, 500);
            Assert.True(view.HasRenderer);
            Assert.Equal(first + 1, view.RendererGeneration);

            // Back to the first size: still one live renderer, not a duplicate.
            Arrange(view, 640, 360);
            Assert.True(view.HasRenderer);
            Assert.Equal(first + 2, view.RendererGeneration);
        }
        finally
        {
            view.Dispose();
        }
    });

    [StaFact]
    public void Dispose_ThenSizeChange_DoesNotRebuildOrThrow() => WpfTestHost.Run(() =>
    {
        var view = new StageView();
        Arrange(view, 640, 360);
        Assert.True(view.HasRenderer);

        view.Dispose();
        Assert.False(view.HasRenderer);
        var generation = view.RendererGeneration;

        Arrange(view, 1000, 600);

        Assert.False(view.HasRenderer);
        Assert.Equal(generation, view.RendererGeneration);
    });

    [StaFact]
    public void CoverPaletteSourceChanges_RebuildTheLiveStage_AndStopAfterDispose() => WpfTestHost.Run(() =>
    {
        var palette = new CoverPalette(
            new CoverColor(0xE8, 0x5D, 0x3A),
            new CoverColor(0x1F, 0xB8, 0xA6),
            new CoverColor(0xD9, 0x4F, 0xE0),
            new CoverColor(0x7A, 0xC9, 0x43),
            new CoverColor(0xE0, 0xC4, 0x3A));
        var source = new CoverPaletteSource();
        var view = new StageView { CoverPaletteSource = source };
        try
        {
            Arrange(view, 640, 360);
            Assert.True(view.HasRenderer);
            var before = view.RebuildCount;

            // A track change points the source at a palette: the live stage
            // rebuilds immediately (leading edge).
            source.Current = palette;
            Assert.Equal(before + 1, view.RebuildCount);

            // A second change inside the throttle window collapses into one
            // trailing rebuild instead of rebuilding on every change.
            source.Current = null;
            Assert.Equal(before + 1, view.RebuildCount);
            Pump(TimeSpan.FromMilliseconds(350));
            Assert.Equal(before + 2, view.RebuildCount);
        }
        finally
        {
            view.Dispose();
        }

        // A disposed stage no longer listens to the source.
        var afterDispose = view.RebuildCount;
        source.Current = palette;
        Assert.Equal(afterDispose, view.RebuildCount);
    });

    [StaFact]
    public void SettingTheCoverPaletteSourceAfterTheRendererExists_IsLive() => WpfTestHost.Run(() =>
    {
        var source = new CoverPaletteSource();
        var view = new StageView();
        try
        {
            Arrange(view, 640, 360);
            Assert.True(view.HasRenderer);

            view.CoverPaletteSource = source;

            // Let the throttle window opened by the attach settle so the next
            // change is measured on a quiet clock.
            Pump(TimeSpan.FromMilliseconds(350));
            var attached = view.RebuildCount;

            // The renderer must already read the newly attached source.
            source.Current = new CoverPalette(
                new CoverColor(0x2F, 0x6F, 0xE0),
                new CoverColor(0xC9, 0xA2, 0x27),
                new CoverColor(0x2B, 0xB6, 0x73),
                new CoverColor(0xE2, 0x3E, 0x8C),
                new CoverColor(0x8E, 0x6B, 0xE8));
            Assert.Equal(attached + 1, view.RebuildCount);
        }
        finally
        {
            view.Dispose();
        }
    });

    [StaFact]
    public void VirtualStagePoint_MapsTheScaledLayerBackToThe1280x720Stage()
    {
        // The layer is the 16:9 virtual stage scaled to fit: at half size the
        // centre of the layer is the centre of the virtual stage.
        Assert.Equal(new Point(640, 360), StageView.ToVirtualStagePoint(new Point(320, 180), 640, 360));

        // Full size maps identically.
        Assert.Equal(new Point(1280, 720), StageView.ToVirtualStagePoint(new Point(1280, 720), 1280, 720));

        // The layer edges are inclusive and map onto the virtual stage edges.
        Assert.Equal(new Point(0, 0), StageView.ToVirtualStagePoint(new Point(0, 0), 640, 360));
        Assert.Equal(new Point(1280, 720), StageView.ToVirtualStagePoint(new Point(640, 360), 640, 360));

        // A cursor outside the visible stage area yields no coordinate at all:
        // the settings panel around the stage and points outside the window
        // must not trigger the parallax, even right next to a lyric line.
        Assert.Null(StageView.ToVirtualStagePoint(new Point(-1, 180), 640, 360));
        Assert.Null(StageView.ToVirtualStagePoint(new Point(641, 180), 640, 360));
        Assert.Null(StageView.ToVirtualStagePoint(new Point(320, -1), 640, 360));
        Assert.Null(StageView.ToVirtualStagePoint(new Point(320, 361), 640, 360));
        Assert.Null(StageView.ToVirtualStagePoint(new Point(-64, -36), 640, 360));
        Assert.Null(StageView.ToVirtualStagePoint(new Point(double.NaN, 10), 640, 360));

        // Before layout (or with a collapsed layer) there is no cursor.
        Assert.Null(StageView.ToVirtualStagePoint(new Point(10, 10), 0, 360));
        Assert.Null(StageView.ToVirtualStagePoint(new Point(10, 10), 640, 0));
    }

    private static void Arrange(StageView view, double width, double height)
    {
        view.Measure(new Size(width, height));
        view.Arrange(new Rect(0, 0, width, height));
        view.UpdateLayout();
    }

    private static void Pump(TimeSpan duration)
    {
        var frame = new DispatcherFrame();
        var timer = new DispatcherTimer(DispatcherPriority.Background)
        {
            Interval = duration,
        };
        timer.Tick += (_, _) =>
        {
            timer.Stop();
            frame.Continue = false;
        };
        timer.Start();
        Dispatcher.PushFrame(frame);
    }
}
