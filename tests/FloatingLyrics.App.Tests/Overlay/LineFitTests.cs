using FloatingLyrics.App.Overlay.Rendering;

namespace FloatingLyrics.App.Tests.Overlay;

/// <summary>
/// Locks down the long-line fit ratio: clamp the measured width into the
/// configured maximum, never enlarge, and leave the line alone when either
/// dimension is unknown.
/// </summary>
public class LineFitTests
{
    [Fact]
    public void FitScale_MeasuredWiderThanMax_ClampsToTheRatio()
    {
        Assert.Equal(2.0 / 3.0, LineFit.FitScale(1200, 800, 0.5), 6);
    }

    [Fact]
    public void FitScale_MeasuredFits_StaysAtOne()
    {
        Assert.Equal(1.0, LineFit.FitScale(400, 800, 0.5));
    }

    [Fact]
    public void FitScale_MeasuredFarTooWide_ClampsToTheMinimum()
    {
        Assert.Equal(0.5, LineFit.FitScale(4000, 800, 0.5));
    }

    [Fact]
    public void FitScale_NoMaximum_StaysAtOne()
    {
        Assert.Equal(1.0, LineFit.FitScale(400, 0, 0.5));
    }

    [Fact]
    public void FitScale_NoMeasuredWidth_StaysAtOne()
    {
        Assert.Equal(1.0, LineFit.FitScale(0, 800, 0.5));
    }

    [Fact]
    public void ContentLimit_UsesTheConfiguredVisibleWidth()
    {
        // 30% of a 1920 monitor is narrower than the padded surface cap, so the
        // user's width budget wins: the transparent padding must not shrink the
        // lyric a second time.
        Assert.Equal(576, LineFit.ContentLimit(576, 1920, 120));
    }

    [Fact]
    public void ContentLimit_HighRatio_LeavesRoomForThePadding()
    {
        Assert.Equal(1680, LineFit.ContentLimit(1728, 1920, 120));
    }

    [Fact]
    public void ContentLimit_NoConfiguredMaximum_KeepsTheUnknownLimit()
    {
        Assert.Equal(0, LineFit.ContentLimit(0, 1920, 120));
    }

    [Fact]
    public void ContentLimit_TinyMonitor_NeverReturnsLessThanOnePixel()
    {
        Assert.Equal(1, LineFit.ContentLimit(576, 200, 120));
    }

    [Fact]
    public void RefineFontSize_SlightlyOver_StaysCloseToTheCurrentSize()
    {
        // The first proportional rebuild landed 14 dp over the limit. The
        // refined size follows that small error instead of jumping to the
        // minimum scale (which made a whole long line tiny).
        var refined = LineFit.RefineFontSize(21, 28, 590, 576, 0.5);

        Assert.Equal(21.0 * 576 / 590, refined, 6);
        Assert.True(refined > 28 * 0.5);
    }

    [Fact]
    public void RefineFontSize_StillFarTooWide_ClampsToTheAbsoluteMinimum()
    {
        Assert.Equal(14, LineFit.RefineFontSize(21, 28, 1200, 576, 0.5));
    }

    [Fact]
    public void RefineFontSize_MeasuredFits_NeverEnlarges()
    {
        Assert.Equal(21, LineFit.RefineFontSize(21, 28, 400, 576, 0.5));
    }

    [Fact]
    public void RefineFontSize_NoMaximum_KeepsTheCurrentSize()
    {
        Assert.Equal(21, LineFit.RefineFontSize(21, 28, 590, 0, 0.5));
    }

    [Fact]
    public void RefineFontSize_AlreadyAtTheFloor_DoesNotShrinkFurther()
    {
        Assert.Equal(14, LineFit.RefineFontSize(14, 28, 1200, 576, 0.5));
    }
}
