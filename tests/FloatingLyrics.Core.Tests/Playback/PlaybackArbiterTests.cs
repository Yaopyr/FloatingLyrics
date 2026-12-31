namespace FloatingLyrics.Core.Playback;

public class PlaybackArbiterTests
{
    private static readonly TimeSpan Duration = TimeSpan.FromMinutes(4);
    private static readonly TimeSpan NoDuration = TimeSpan.Zero;

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void Decide_WithUsableDuration_SelectsSmtcTimeline(bool isNetease)
    {
        Assert.Equal(ClockSource.SmtcTimeline, PlaybackArbiter.Decide(isNetease, Duration));
    }

    [Fact]
    public void Decide_MissingTimeline_NeteaseSession_IsNoProgress()
    {
        Assert.Equal(ClockSource.NoProgress, PlaybackArbiter.Decide(isNetease: true, NoDuration));
    }

    [Fact]
    public void Decide_MissingTimeline_NonNeteaseSession_IsFreeRun()
    {
        Assert.Equal(ClockSource.FreeRun, PlaybackArbiter.Decide(isNetease: false, NoDuration));
    }

    [Theory]
    [InlineData(true, true)]
    [InlineData(false, false)]
    public void NeteaseSession_IsTheOnlyNonSeekableSession(bool isNetease, bool expectedNonSeekable)
    {
        Assert.Equal(expectedNonSeekable, PlaybackArbiter.IsNonSeekable(isNetease));
    }
}
