using FloatingLyrics.App.Audio;

namespace FloatingLyrics.App.Tests.Audio;

public class MusicReactivePolicyTests
{
    [Theory]
    [InlineData(true, true, true, true, true)]
    [InlineData(true, true, true, false, false)]
    [InlineData(true, true, false, true, false)]
    [InlineData(true, false, true, true, false)]
    [InlineData(false, true, true, true, false)]
    public void ShouldCapture_RequiresAllConditions(
        bool enabled,
        bool userVisible,
        bool hasVisibleLyrics,
        bool playbackActive,
        bool expected) =>
        Assert.Equal(
            expected,
            MusicReactivePolicy.ShouldCapture(enabled, userVisible, hasVisibleLyrics, playbackActive));
}
