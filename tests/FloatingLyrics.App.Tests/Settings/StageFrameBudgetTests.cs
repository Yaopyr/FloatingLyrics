using FloatingLyrics.App.Settings.Stage;

namespace FloatingLyrics.App.Tests.Settings;

/// <summary>
/// Design doc section 8.4: the stage targets 8 ms per UI-thread frame and
/// degrades the next frame to the most changed line when the budget is blown.
/// </summary>
public class StageFrameBudgetTests
{
    [Theory]
    [InlineData(0, 0, false)]
    [InlineData(7.9, 7.9, false)]
    [InlineData(8.0, 8.0, false)]
    [InlineData(8.1, 4.0, true)]
    [InlineData(4.0, 8.1, true)]
    public void ShouldDegrade_OnlyWhenTheBudgetIsExceeded(
        double lastFrameMs,
        double smoothedMs,
        bool expected) =>
        Assert.Equal(expected, StageFrameBudget.ShouldDegrade(lastFrameMs, smoothedMs));

    [Fact]
    public void Smooth_SeedsFromTheFirstFrameThenAverages()
    {
        Assert.Equal(12, StageFrameBudget.Smooth(0, 12));
        Assert.Equal(12 * 0.8 + 4 * 0.2, StageFrameBudget.Smooth(12, 4), 6);
    }
}
