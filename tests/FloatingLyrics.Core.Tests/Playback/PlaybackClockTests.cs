namespace FloatingLyrics.Core.Playback;

public class PlaybackClockTests
{
    private static readonly DateTimeOffset Start = DateTimeOffset.Parse("2026-01-01T00:00:00Z");

    private static PlaybackSnapshot Snapshot(
        double positionSeconds,
        double durationSeconds,
        bool isPlaying,
        DateTimeOffset sampledAt,
        ClockSource source = ClockSource.SmtcTimeline) =>
        new(TimeSpan.FromSeconds(positionSeconds), TimeSpan.FromSeconds(durationSeconds), isPlaying, sampledAt, source);

    [Fact]
    public void Clock_AdvancesWithWallTime_WhilePlaying()
    {
        var clock = new PlaybackClock();
        clock.TrackSong(TimeSpan.FromMinutes(4));

        Assert.False(clock.Update(Snapshot(10, 240, true, Start), Start));
        Assert.Equal(TimeSpan.FromSeconds(12), clock.GetPosition(Start.AddSeconds(2)));
        Assert.True(clock.IsPlaying);
    }

    [Fact]
    public void Clock_PauseFreezes_ResumeContinues()
    {
        var clock = new PlaybackClock();
        clock.TrackSong(TimeSpan.FromMinutes(4));
        clock.Update(Snapshot(10, 240, true, Start), Start);

        Assert.False(clock.Update(Snapshot(10, 240, false, Start.AddSeconds(2)), Start.AddSeconds(2)));

        Assert.False(clock.IsPlaying);
        Assert.Equal(TimeSpan.FromSeconds(10), clock.GetPosition(Start.AddSeconds(20)));

        clock.Update(Snapshot(10, 240, true, Start.AddSeconds(20)), Start.AddSeconds(20));

        Assert.True(clock.IsPlaying);
        Assert.Equal(TimeSpan.FromSeconds(12), clock.GetPosition(Start.AddSeconds(22)));
    }

    [Fact]
    public void Clock_PauseWithLargeJump_IsSeek()
    {
        var clock = new PlaybackClock();
        clock.TrackSong(TimeSpan.FromMinutes(4));
        clock.Update(Snapshot(10, 240, true, Start), Start);

        Assert.True(clock.Update(Snapshot(60, 240, false, Start.AddSeconds(2)), Start.AddSeconds(2)));
        Assert.False(clock.IsPlaying);
        Assert.Equal(TimeSpan.FromSeconds(60), clock.GetPosition(Start.AddSeconds(30)));
    }

    [Fact]
    public void Clock_DetectsLargeJump_AsSeek()
    {
        var clock = new PlaybackClock();
        clock.TrackSong(TimeSpan.FromMinutes(4));
        clock.Update(Snapshot(10, 240, true, Start), Start);

        Assert.True(clock.Update(Snapshot(60, 240, true, Start.AddSeconds(2)), Start.AddSeconds(2)));
        Assert.Equal(TimeSpan.FromSeconds(60), clock.GetPosition(Start.AddSeconds(2)));
    }

    [Fact]
    public void Clock_CorrectsDriftAboveThreshold()
    {
        var clock = new PlaybackClock();
        clock.TrackSong(TimeSpan.FromMinutes(4));
        clock.Update(Snapshot(10, 240, true, Start), Start);

        Assert.False(clock.Update(Snapshot(11, 240, true, Start.AddSeconds(2)), Start.AddSeconds(2)));
        Assert.Equal(TimeSpan.FromSeconds(11), clock.GetPosition(Start.AddSeconds(2)));
        Assert.Equal(TimeSpan.FromSeconds(13), clock.GetPosition(Start.AddSeconds(4)));
    }

    [Fact]
    public void Clock_CorrectsSmallForwardDriftAfterTightenedThreshold()
    {
        var clock = new PlaybackClock();
        clock.TrackSong(TimeSpan.FromMinutes(4));
        clock.Update(Snapshot(10, 240, true, Start), Start);

        // Predicted 11s; reported 300ms ahead, above the 250ms forward threshold.
        Assert.False(clock.Update(Snapshot(11.3, 240, true, Start.AddSeconds(1)), Start.AddSeconds(1)));
        Assert.Equal(TimeSpan.FromSeconds(11.3), clock.GetPosition(Start.AddSeconds(1)));
    }

    [Fact]
    public void Clock_IgnoresSmallBackwardDrift()
    {
        var clock = new PlaybackClock();
        clock.TrackSong(TimeSpan.FromMinutes(4));
        clock.Update(Snapshot(10, 240, true, Start), Start);

        // Predicted 11s; reported 300ms behind, below the relaxed 600ms backward
        // threshold, so the clock keeps its own estimate.
        Assert.False(clock.Update(Snapshot(10.7, 240, true, Start.AddSeconds(1)), Start.AddSeconds(1)));
        Assert.Equal(TimeSpan.FromSeconds(11), clock.GetPosition(Start.AddSeconds(1)));
    }

    [Fact]
    public void Clock_CorrectsBackwardDriftAboveTheBackwardThreshold()
    {
        var clock = new PlaybackClock();
        clock.TrackSong(TimeSpan.FromMinutes(4));
        clock.Update(Snapshot(10, 240, true, Start), Start);

        // Predicted 11s; reported 700ms behind, above the 600ms backward threshold.
        Assert.False(clock.Update(Snapshot(10.3, 240, true, Start.AddSeconds(1)), Start.AddSeconds(1)));
        Assert.Equal(TimeSpan.FromSeconds(10.3), clock.GetPosition(Start.AddSeconds(1)));
    }

    [Fact]
    public void Clock_NetEaseMemorySource_AdvancesLikeTimeline()
    {
        var clock = new PlaybackClock();
        clock.TrackSong(TimeSpan.FromMinutes(4));

        Assert.False(clock.Update(Snapshot(10, 240, true, Start, ClockSource.NetEaseMemory), Start));

        Assert.Equal(TimeSpan.FromSeconds(12), clock.GetPosition(Start.AddSeconds(2)));
        Assert.True(clock.IsPlaying);
    }

    [Fact]
    public void Clock_MissingDuration_StillAdvances()
    {
        var clock = new PlaybackClock();
        clock.TrackSong(TimeSpan.Zero);

        Assert.False(clock.Update(Snapshot(5, 0, true, Start, ClockSource.FreeRun), Start));

        // Free-run ignores the meaningless reported position and advances from
        // its own anchor (0s here).
        Assert.Equal(TimeSpan.FromSeconds(2), clock.GetPosition(Start.AddSeconds(2)));
        Assert.True(clock.IsPlaying);
    }

    [Fact]
    public void Clock_NoTimeline_KeepsAdvancingWithoutReset()
    {
        var clock = new PlaybackClock();
        clock.TrackSong(TimeSpan.Zero);

        var previous = TimeSpan.Zero;
        for (var i = 0; i <= 5; i++)
        {
            var at = Start.AddMilliseconds(i * 800);
            clock.Update(Snapshot(0, 0, true, at, ClockSource.FreeRun), at);

            var position = clock.GetPosition(at);
            Assert.True(position >= previous, $"position went backwards at step {i}");
            previous = position;
        }

        Assert.Equal(TimeSpan.FromSeconds(4), clock.GetPosition(Start.AddMilliseconds(4000)));
        Assert.True(clock.IsPlaying);
    }

    [Fact]
    public void Clock_NoTimeline_PauseFreezesAtEstimatedPosition()
    {
        var clock = new PlaybackClock();
        clock.TrackSong(TimeSpan.Zero);
        clock.Update(Snapshot(0, 0, true, Start, ClockSource.FreeRun), Start);

        Assert.False(clock.Update(Snapshot(0, 0, false, Start.AddSeconds(2), ClockSource.FreeRun), Start.AddSeconds(2)));

        Assert.False(clock.IsPlaying);
        Assert.Equal(TimeSpan.FromSeconds(2), clock.GetPosition(Start.AddSeconds(2)));
        Assert.Equal(TimeSpan.FromSeconds(2), clock.GetPosition(Start.AddSeconds(10)));

        clock.Update(Snapshot(0, 0, false, Start.AddSeconds(12), ClockSource.FreeRun), Start.AddSeconds(12));
        Assert.Equal(TimeSpan.FromSeconds(2), clock.GetPosition(Start.AddSeconds(20)));

        clock.Update(Snapshot(0, 0, true, Start.AddSeconds(13), ClockSource.FreeRun), Start.AddSeconds(13));

        Assert.True(clock.IsPlaying);
        Assert.Equal(TimeSpan.FromSeconds(4), clock.GetPosition(Start.AddSeconds(15)));
    }

    [Fact]
    public void Clock_TimelineAppearsLater_ReanchorsAndResumes()
    {
        var clock = new PlaybackClock();
        clock.TrackSong(TimeSpan.Zero);
        clock.Update(Snapshot(0, 0, true, Start, ClockSource.FreeRun), Start);
        clock.Update(Snapshot(0, 0, true, Start.AddSeconds(2), ClockSource.FreeRun), Start.AddSeconds(2));
        Assert.Equal(TimeSpan.FromSeconds(2), clock.GetPosition(Start.AddSeconds(2)));

        Assert.False(clock.Update(Snapshot(10, 240, true, Start.AddSeconds(3)), Start.AddSeconds(3)));

        Assert.Equal(TimeSpan.FromSeconds(10), clock.GetPosition(Start.AddSeconds(3)));
        Assert.Equal(TimeSpan.FromSeconds(12), clock.GetPosition(Start.AddSeconds(5)));
        Assert.True(clock.IsPlaying);
    }

    [Fact]
    public void Clock_NoTimelinePause_ThenTimelineAppears_ReanchorsWithoutSeek()
    {
        var clock = new PlaybackClock();
        clock.TrackSong(TimeSpan.Zero);
        clock.Update(Snapshot(0, 0, true, Start, ClockSource.FreeRun), Start);
        clock.Update(Snapshot(0, 0, false, Start.AddSeconds(2), ClockSource.FreeRun), Start.AddSeconds(2));
        Assert.Equal(TimeSpan.FromSeconds(2), clock.GetPosition(Start.AddSeconds(5)));

        Assert.False(clock.Update(Snapshot(10, 240, false, Start.AddSeconds(5)), Start.AddSeconds(5)));

        Assert.False(clock.IsPlaying);
        Assert.Equal(TimeSpan.FromSeconds(10), clock.GetPosition(Start.AddSeconds(9)));
    }

    [Fact]
    public void Clock_NoTimeline_FreeRunClampsToKnownDuration()
    {
        var clock = new PlaybackClock();
        clock.TrackSong(TimeSpan.FromSeconds(3));
        clock.Update(Snapshot(0, 0, true, Start, ClockSource.FreeRun), Start);

        Assert.Equal(TimeSpan.FromSeconds(3), clock.GetPosition(Start.AddSeconds(10)));
        Assert.Equal(TimeSpan.FromSeconds(3), clock.GetPosition(Start.AddSeconds(10.5)));
    }

    [Fact]
    public void Clock_TimelineDisappearsAndReappears_ReanchorsWithoutSeek()
    {
        var clock = new PlaybackClock();
        clock.TrackSong(TimeSpan.FromMinutes(4));
        Assert.False(clock.Update(Snapshot(10, 240, true, Start), Start));
        Assert.True(clock.Update(Snapshot(30, 240, true, Start.AddSeconds(2)), Start.AddSeconds(2)));

        clock.Update(Snapshot(0, 0, true, Start.AddSeconds(3), ClockSource.FreeRun), Start.AddSeconds(3));
        Assert.Equal(TimeSpan.FromSeconds(31), clock.GetPosition(Start.AddSeconds(3)));

        Assert.False(clock.Update(Snapshot(80, 240, true, Start.AddSeconds(4)), Start.AddSeconds(4)));
        Assert.Equal(TimeSpan.FromSeconds(80), clock.GetPosition(Start.AddSeconds(4)));
    }

    [Fact]
    public void Clock_ClampsToDuration()
    {
        var clock = new PlaybackClock();
        clock.TrackSong(TimeSpan.FromMinutes(4));
        clock.Update(Snapshot(239, 240, true, Start), Start);

        Assert.Equal(TimeSpan.FromMinutes(4), clock.GetPosition(Start.AddSeconds(5)));

        clock.Reset();
        clock.Update(Snapshot(-3, 240, false, Start), Start);

        Assert.Equal(TimeSpan.Zero, clock.GetPosition(Start));
    }

    [Fact]
    public void Clock_Reset_ClearsState()
    {
        var clock = new PlaybackClock();
        clock.TrackSong(TimeSpan.FromMinutes(4));
        clock.Update(Snapshot(10, 240, true, Start), Start);

        clock.Reset();

        Assert.False(clock.IsPlaying);
        Assert.Equal(TimeSpan.Zero, clock.GetPosition(Start.AddSeconds(30)));
        Assert.False(clock.Update(Snapshot(60, 240, true, Start.AddSeconds(30)), Start.AddSeconds(30)));
        Assert.Equal(TimeSpan.FromSeconds(60), clock.GetPosition(Start.AddSeconds(30)));
    }

    [Fact]
    public void Clock_NoProgress_BeforeFirstTimeline_StaysAtZero()
    {
        var clock = new PlaybackClock();
        clock.TrackSong(TimeSpan.FromMinutes(4));

        clock.Update(Snapshot(0, 0, true, Start, ClockSource.NoProgress), Start);

        Assert.Equal(TimeSpan.Zero, clock.GetPosition(Start.AddSeconds(15)));
        Assert.True(clock.IsPlaying);
    }

    [Fact]
    public void Clock_NoProgress_StaysFrozen_WithoutWallClockDrift()
    {
        var clock = new PlaybackClock();
        clock.TrackSong(TimeSpan.FromMinutes(4));
        clock.Update(Snapshot(10, 240, true, Start), Start);

        Assert.False(clock.Update(Snapshot(0, 0, true, Start.AddSeconds(2), ClockSource.NoProgress), Start.AddSeconds(2)));

        Assert.Equal(TimeSpan.FromSeconds(12), clock.GetPosition(Start.AddSeconds(20)));
        Assert.Equal(TimeSpan.FromSeconds(12), clock.GetPosition(Start.AddSeconds(40)));
        Assert.True(clock.IsPlaying);
    }

    [Fact]
    public void Clock_NoProgress_FollowsSmtcPlayState_WithoutUnfreezing()
    {
        var clock = new PlaybackClock();
        clock.TrackSong(TimeSpan.FromMinutes(4));
        clock.Update(Snapshot(10, 240, true, Start), Start);

        Assert.False(clock.Update(Snapshot(0, 0, false, Start.AddSeconds(2), ClockSource.NoProgress), Start.AddSeconds(2)));

        Assert.False(clock.IsPlaying);
        Assert.Equal(TimeSpan.FromSeconds(12), clock.GetPosition(Start.AddSeconds(20)));

        clock.Update(Snapshot(0, 0, true, Start.AddSeconds(12), ClockSource.NoProgress), Start.AddSeconds(12));

        Assert.True(clock.IsPlaying);
        Assert.Equal(TimeSpan.FromSeconds(12), clock.GetPosition(Start.AddSeconds(20)));
    }

    [Fact]
    public void Clock_NoProgress_NeverReportsSeek()
    {
        var clock = new PlaybackClock();
        clock.TrackSong(TimeSpan.FromMinutes(4));
        clock.Update(Snapshot(10, 240, true, Start), Start);

        var seek = clock.Update(Snapshot(0, 0, true, Start.AddSeconds(2), ClockSource.NoProgress), Start.AddSeconds(2));

        Assert.False(seek);
        Assert.Equal(TimeSpan.FromSeconds(12), clock.GetPosition(Start.AddSeconds(20)));
    }

    [Fact]
    public void Clock_NoProgress_TimelineReappears_ReanchorsWithoutSeek()
    {
        var clock = new PlaybackClock();
        clock.TrackSong(TimeSpan.FromMinutes(4));
        clock.Update(Snapshot(10, 240, true, Start), Start);
        clock.Update(Snapshot(0, 0, true, Start.AddSeconds(2), ClockSource.NoProgress), Start.AddSeconds(2));
        Assert.Equal(TimeSpan.FromSeconds(12), clock.GetPosition(Start.AddSeconds(10)));

        Assert.False(clock.Update(Snapshot(40, 240, true, Start.AddSeconds(11)), Start.AddSeconds(11)));

        Assert.Equal(TimeSpan.FromSeconds(40), clock.GetPosition(Start.AddSeconds(11)));
        Assert.Equal(TimeSpan.FromSeconds(42), clock.GetPosition(Start.AddSeconds(13)));
    }
}
