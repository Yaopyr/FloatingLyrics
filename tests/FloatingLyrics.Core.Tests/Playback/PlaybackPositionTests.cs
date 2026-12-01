namespace FloatingLyrics.Core.Playback;

public class PlaybackPositionTests
{
    private static readonly DateTimeOffset Start = DateTimeOffset.Parse("2026-01-01T00:00:00Z");

    [Fact]
    public void Project_Playing_AddsTheAgeSinceLastUpdate()
    {
        var projected = PlaybackPosition.Project(
            TimeSpan.FromSeconds(10),
            isPlaying: true,
            Start,
            Start.AddSeconds(1));

        Assert.Equal(TimeSpan.FromSeconds(11), projected);
    }

    [Fact]
    public void Project_Paused_KeepsReported()
    {
        var projected = PlaybackPosition.Project(
            TimeSpan.FromSeconds(10),
            isPlaying: false,
            Start,
            Start.AddSeconds(1));

        Assert.Equal(TimeSpan.FromSeconds(10), projected);
    }

    [Fact]
    public void Project_MissingUpdateTime_KeepsReported()
    {
        var projected = PlaybackPosition.Project(
            TimeSpan.FromSeconds(10),
            isPlaying: true,
            default,
            Start.AddSeconds(1));

        Assert.Equal(TimeSpan.FromSeconds(10), projected);
    }

    [Fact]
    public void Project_FutureUpdateTime_KeepsReported()
    {
        var projected = PlaybackPosition.Project(
            TimeSpan.FromSeconds(10),
            isPlaying: true,
            Start.AddSeconds(2),
            Start.AddSeconds(1));

        Assert.Equal(TimeSpan.FromSeconds(10), projected);
    }

    [Fact]
    public void Project_ZeroAge_KeepsReported()
    {
        var projected = PlaybackPosition.Project(
            TimeSpan.FromSeconds(10),
            isPlaying: true,
            Start,
            Start);

        Assert.Equal(TimeSpan.FromSeconds(10), projected);
    }

    [Fact]
    public void Project_AgeExactlyThreeSeconds_StillProjects()
    {
        var projected = PlaybackPosition.Project(
            TimeSpan.FromSeconds(10),
            isPlaying: true,
            Start,
            Start.AddSeconds(3));

        Assert.Equal(TimeSpan.FromSeconds(13), projected);
    }

    [Fact]
    public void Project_StaleUpdate_KeepsReported()
    {
        var projected = PlaybackPosition.Project(
            TimeSpan.FromSeconds(10),
            isPlaying: true,
            Start,
            Start.AddSeconds(5));

        Assert.Equal(TimeSpan.FromSeconds(10), projected);
    }
}
