using FloatingLyrics.App.Overlay.Rendering;

namespace FloatingLyrics.App.Tests.Overlay;

public class ReclaimTrimPolicyTests
{
    [Fact]
    public void ShouldDisableTrim_NewSpikeAfterCleanBefore_ReturnsTrue()
    {
        var before = new FrameTiming(AverageMs: 4, MaxMs: 16, Count: 120);
        var after = new FrameTiming(AverageMs: 5, MaxMs: 40, Count: 90);

        Assert.True(ReclaimTrimPolicy.ShouldDisableTrim(before, after));
    }

    [Fact]
    public void ShouldDisableTrim_CleanAfter_ReturnsFalse()
    {
        var before = new FrameTiming(AverageMs: 4, MaxMs: 16, Count: 120);
        var after = new FrameTiming(AverageMs: 5, MaxMs: 20, Count: 90);

        Assert.False(ReclaimTrimPolicy.ShouldDisableTrim(before, after));
    }

    [Fact]
    public void ShouldDisableTrim_BeforeAlreadySpiky_ReturnsFalse()
    {
        var before = new FrameTiming(AverageMs: 4, MaxMs: 50, Count: 120);
        var after = new FrameTiming(AverageMs: 5, MaxMs: 60, Count: 90);

        Assert.False(ReclaimTrimPolicy.ShouldDisableTrim(before, after));
    }

    [Fact]
    public void ShouldDisableTrim_EmptyAfter_ReturnsFalse()
    {
        var before = new FrameTiming(AverageMs: 4, MaxMs: 16, Count: 120);

        Assert.False(ReclaimTrimPolicy.ShouldDisableTrim(before, default));
    }
}
