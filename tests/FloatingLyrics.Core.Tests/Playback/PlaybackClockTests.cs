namespace FloatingLyrics.Core.Playback;

public class PlaybackClockTests
{
    private static readonly DateTimeOffset Start = DateTimeOffset.Parse("2026-01-01T00:00:00Z");

    private static PlaybackSnapshot Snapshot(double positionSeconds, double durationSeconds, bool isPlaying, DateTimeOffset sampledAt) =>
        new(TimeSpan.FromSeconds(positionSeconds), TimeSpan.FromSeconds(durationSeconds), isPlaying, sampledAt);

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
    public void Clock_MissingDuration_StillAdvances()
    {
        var clock = new PlaybackClock();
        clock.TrackSong(TimeSpan.Zero);

        Assert.False(clock.Update(Snapshot(5, 0, true, Start), Start));

        Assert.Equal(TimeSpan.FromSeconds(7), clock.GetPosition(Start.AddSeconds(2)));
        Assert.True(clock.IsPlaying);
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
}
