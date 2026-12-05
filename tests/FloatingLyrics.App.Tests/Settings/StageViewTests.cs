using System.Windows;
using System.Windows.Threading;
using FloatingLyrics.App.Settings.Stage;

namespace FloatingLyrics.App.Tests.Settings;

/// <summary>
/// The stage view's lifecycle around the <see cref="WriteableBitmap"/> and the
/// <see cref="StageRenderer"/>: a resize recreates the pair exactly once, a
/// burst of configuration changes coalesces into one rebuild, and Dispose
/// detaches the handlers so a later size change is inert.
/// </summary>
public class StageViewTests
{
    [StaFact]
    public void BurstOfRefreshes_CoalescesIntoOneRebuild() => WpfTestHost.Run(() =>
    {
        var view = new StageView();
        try
        {
            Arrange(view, 640, 360);
            Assert.True(view.HasRenderer);

            var before = view.RebuildCount;
            for (var i = 0; i < 10; i++)
            {
                view.Refresh();
            }

            // The burst is still pending; no rebuild ran synchronously.
            Assert.Equal(before, view.RebuildCount);

            Pump(TimeSpan.FromMilliseconds(350));
            Assert.Equal(before + 1, view.RebuildCount);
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
