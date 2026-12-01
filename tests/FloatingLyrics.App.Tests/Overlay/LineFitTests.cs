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
}
