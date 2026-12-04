using FloatingLyrics.App.Audio;

namespace FloatingLyrics.App.Tests.Audio;

public class MusicAvailabilityTrackerTests
{
    [Fact]
    public void IsUnavailable_UntilAudibleThenExpiresAfterThreeSeconds()
    {
        var tracker = new MusicAvailabilityTracker(TimeSpan.FromSeconds(3));

        Assert.False(tracker.IsAvailable(0));

        tracker.ReportAudible(1000);
        Assert.True(tracker.IsAvailable(1000));
        Assert.True(tracker.IsAvailable(3999));
        Assert.False(tracker.IsAvailable(4000));

        tracker.ReportAudible(5000);
        Assert.True(tracker.IsAvailable(5000));

        tracker.Reset();
        Assert.False(tracker.IsAvailable(5000));
    }
}
