using FloatingLyrics.App.Overlay;

namespace FloatingLyrics.App.Tests.Overlay;

/// <summary>
/// The 60 ms parallax poll must not duplicate the per-frame cursor read while
/// the 16 ms frame clock runs, must still read once the clock has stopped so it
/// can wake the frame clock again, and must never read without a visible line
/// or while the overlay is hidden.
/// </summary>
public class OverlayParallaxPollTests
{
    [Fact]
    public void Poll_SkipsTheReadWhileTheFrameClockIsRunning()
    {
        Assert.False(OverlayManager.PollShouldReadCursor(shouldPoll: true, frameClockRunning: true));
    }

    [Fact]
    public void Poll_ReadsWhenTheClockHasStoppedSoTheNextPollCanWakeIt()
    {
        Assert.True(OverlayManager.PollShouldReadCursor(shouldPoll: true, frameClockRunning: false));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void Poll_NeverReadsWithoutAVisibleLineOrWhileHidden(bool frameClockRunning)
    {
        Assert.False(OverlayManager.PollShouldReadCursor(shouldPoll: false, frameClockRunning));
    }
}
