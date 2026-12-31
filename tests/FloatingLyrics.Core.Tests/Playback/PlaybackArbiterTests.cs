using FloatingLyrics.Core.Netease.MemoryClock;

namespace FloatingLyrics.Core.Playback;

public class PlaybackArbiterTests
{
    private static readonly TimeSpan Duration = TimeSpan.FromMinutes(4);
    private static readonly TimeSpan NoDuration = TimeSpan.Zero;
    private static readonly DateTimeOffset Now = DateTimeOffset.Parse("2026-01-01T00:00:00Z");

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

    [Fact]
    public void Arbitrate_FreshMemory_WinsAndUsesMemoryReading()
    {
        var memory = Memory(status: 1, position: 65, duration: 240, sampledAt: Now.AddMilliseconds(-100));

        var verdict = PlaybackArbiter.Arbitrate(Inputs(memory: memory));

        Assert.Equal(ClockSource.NetEaseMemory, verdict.Source);
        Assert.Equal(TimeSpan.FromSeconds(65), verdict.Position);
        Assert.Equal(TimeSpan.FromSeconds(240), verdict.Duration);
        Assert.True(verdict.IsPlaying);
        Assert.Equal(memory.SampledAt, verdict.AsOf);
    }

    [Fact]
    public void Arbitrate_FreshMemoryPaused_ReportsPausedFromMemory()
    {
        var memory = Memory(status: 2, position: 65, duration: 240, sampledAt: Now.AddSeconds(-1));

        var verdict = PlaybackArbiter.Arbitrate(Inputs(smtcPlaying: true, memory: memory));

        Assert.Equal(ClockSource.NetEaseMemory, verdict.Source);
        Assert.False(verdict.IsPlaying);
    }

    [Fact]
    public void Arbitrate_FreshMemoryOtherStatus_FallsBackToSmtcPlayState()
    {
        var memory = Memory(status: 0, position: 65, duration: 240, sampledAt: Now.AddMilliseconds(-100));

        var verdict = PlaybackArbiter.Arbitrate(Inputs(smtcPlaying: true, memory: memory));

        Assert.Equal(ClockSource.NetEaseMemory, verdict.Source);
        Assert.True(verdict.IsPlaying);
    }

    [Fact]
    public void Arbitrate_StaleMemory_FallsBackToSmtcTimeline()
    {
        // Playing tier freshness floor is 1s; a 2s-old snapshot is stale.
        var memory = Memory(status: 1, position: 65, duration: 240, sampledAt: Now.AddSeconds(-2));

        var verdict = PlaybackArbiter.Arbitrate(
            Inputs(smtcDuration: 240, smtcPosition: 10, smtcPlaying: true, smtcUpdated: Now.AddMilliseconds(-300), memory: memory));

        Assert.Equal(ClockSource.SmtcTimeline, verdict.Source);
        Assert.Equal(TimeSpan.FromSeconds(10), verdict.Position);
        Assert.True(verdict.IsPlaying);
    }

    [Fact]
    public void Arbitrate_StaleMemory_NoSmtcDuration_Netease_IsNoProgress()
    {
        var memory = Memory(status: 1, position: 65, duration: 240, sampledAt: Now.AddSeconds(-2));

        var verdict = PlaybackArbiter.Arbitrate(Inputs(memory: memory));

        Assert.Equal(ClockSource.NoProgress, verdict.Source);
    }

    [Fact]
    public void Arbitrate_BothValid_SmtcNewer_Wins()
    {
        var memory = Memory(status: 1, position: 65, duration: 240, sampledAt: Now.AddSeconds(-1));

        var verdict = PlaybackArbiter.Arbitrate(
            Inputs(smtcDuration: 240, smtcPosition: 20, smtcPlaying: true, smtcUpdated: Now.AddMilliseconds(-100), memory: memory));

        Assert.Equal(ClockSource.SmtcTimeline, verdict.Source);
        Assert.Equal(TimeSpan.FromSeconds(20), verdict.Position);
    }

    [Fact]
    public void Arbitrate_BothValid_MemoryNewer_Wins()
    {
        var memory = Memory(status: 1, position: 65, duration: 240, sampledAt: Now.AddMilliseconds(-50));

        var verdict = PlaybackArbiter.Arbitrate(
            Inputs(smtcDuration: 240, smtcPosition: 20, smtcPlaying: true, smtcUpdated: Now.AddSeconds(-1), memory: memory));

        Assert.Equal(ClockSource.NetEaseMemory, verdict.Source);
        Assert.Equal(TimeSpan.FromSeconds(65), verdict.Position);
    }

    [Fact]
    public void Arbitrate_BothValid_SameAsOf_MemoryWinsTie()
    {
        var memory = Memory(status: 1, position: 65, duration: 240, sampledAt: Now);

        var verdict = PlaybackArbiter.Arbitrate(
            Inputs(smtcDuration: 240, smtcPosition: 20, smtcPlaying: true, smtcUpdated: Now, memory: memory));

        Assert.Equal(ClockSource.NetEaseMemory, verdict.Source);
        Assert.Equal(TimeSpan.FromSeconds(65), verdict.Position);
    }

    [Fact]
    public void Arbitrate_FreshMemory_SmtcTimestampMissing_MemoryWins()
    {
        var memory = Memory(status: 1, position: 65, duration: 240, sampledAt: Now.AddMilliseconds(-100));

        var verdict = PlaybackArbiter.Arbitrate(
            Inputs(smtcDuration: 240, smtcPosition: 20, smtcPlaying: true, smtcUpdated: default, memory: memory));

        Assert.Equal(ClockSource.NetEaseMemory, verdict.Source);
        Assert.Equal(TimeSpan.FromSeconds(65), verdict.Position);
    }

    [Theory]
    [InlineData(1, 1.0, true)]
    [InlineData(1, 1.001, false)]
    [InlineData(2, 3.0, true)]
    [InlineData(2, 3.001, false)]
    [InlineData(0, 4.0, true)]
    [InlineData(0, 4.001, false)]
    public void Arbitrate_FreshnessBoundary_FollowsTierWindow(int status, double ageSeconds, bool expectFresh)
    {
        var memory = Memory(status, 65, 240, Now.AddSeconds(-ageSeconds));

        var verdict = PlaybackArbiter.Arbitrate(Inputs(memory: memory));

        Assert.Equal(expectFresh, verdict.Source == ClockSource.NetEaseMemory);
    }

    [Fact]
    public void Arbitrate_NonNetease_IgnoresMemoryReading()
    {
        var memory = Memory(status: 1, position: 65, duration: 240, sampledAt: Now.AddMilliseconds(-100));

        var verdict = PlaybackArbiter.Arbitrate(
            Inputs(isNetease: false, smtcDuration: 240, smtcPosition: 10, smtcPlaying: true, smtcUpdated: Now, memory: memory));

        Assert.Equal(ClockSource.SmtcTimeline, verdict.Source);
        Assert.Equal(TimeSpan.FromSeconds(10), verdict.Position);
    }

    [Fact]
    public void Arbitrate_NoMemory_NonNetease_NoTimeline_IsFreeRun()
    {
        var verdict = PlaybackArbiter.Arbitrate(Inputs(isNetease: false, memory: null));

        Assert.Equal(ClockSource.FreeRun, verdict.Source);
    }

    [Fact]
    public void Arbitrate_NoMemory_Netease_NoTimeline_IsNoProgress()
    {
        var verdict = PlaybackArbiter.Arbitrate(Inputs(memory: null));

        Assert.Equal(ClockSource.NoProgress, verdict.Source);
    }

    private static PlaybackInputs Inputs(
        bool isNetease = true,
        double smtcDuration = 0,
        double smtcPosition = 0,
        bool smtcPlaying = false,
        DateTimeOffset? smtcUpdated = null,
        MemoryClockSnapshot? memory = null,
        DateTimeOffset? now = null) =>
        new(
            isNetease,
            TimeSpan.FromSeconds(smtcDuration),
            TimeSpan.FromSeconds(smtcPosition),
            smtcPlaying,
            smtcUpdated ?? default,
            memory,
            now ?? Now);

    private static MemoryClockSnapshot Memory(int status, double position, double duration, DateTimeOffset sampledAt) =>
        new(position, duration, status, "123456", sampledAt);
}
