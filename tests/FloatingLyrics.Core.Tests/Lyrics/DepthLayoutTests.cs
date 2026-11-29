using FloatingLyrics.Core.Config;

namespace FloatingLyrics.Core.Lyrics;

public class DepthLayoutTests
{
    [Fact]
    public void UnitDepth_LeftFarRightNear_ProducesGradient()
    {
        var far = DepthLayout.UnitDepth(1, 0, +1);
        Assert.Equal(0.78, far.Scale, 6);
        Assert.Equal(0.65, far.Opacity, 6);
        Assert.Equal(3, far.VerticalOffset, 6);

        var center = DepthLayout.UnitDepth(1, 0.5, +1);
        Assert.Equal(1, center.Scale, 6);
        Assert.Equal(1, center.Opacity, 6);
        Assert.Equal(0, center.VerticalOffset, 6);

        var near = DepthLayout.UnitDepth(1, 1, +1);
        Assert.Equal(1.22, near.Scale, 6);
        Assert.Equal(1, near.Opacity, 6);
        Assert.Equal(-3, near.VerticalOffset, 6);
    }

    [Fact]
    public void UnitDepth_RightFarLeftNear_MirrorsGradient()
    {
        var left = DepthLayout.UnitDepth(1, 0, -1);
        Assert.Equal(1.22, left.Scale, 6);
        Assert.Equal(1, left.Opacity, 6);
        Assert.Equal(-3, left.VerticalOffset, 6);

        var right = DepthLayout.UnitDepth(1, 1, -1);
        Assert.Equal(0.78, right.Scale, 6);
        Assert.Equal(0.65, right.Opacity, 6);
        Assert.Equal(3, right.VerticalOffset, 6);
    }

    [Fact]
    public void ResolveDirection_UsesModeAndRandom()
    {
        Assert.Equal(1, DepthLayout.ResolveDirection(DepthDirection.LeftFarRightNear, -1));
        Assert.Equal(-1, DepthLayout.ResolveDirection(DepthDirection.RightFarLeftNear, 1));
        Assert.Equal(1, DepthLayout.ResolveDirection(DepthDirection.Random, 0.2));
        Assert.Equal(-1, DepthLayout.ResolveDirection(DepthDirection.Random, -0.2));
    }

    [Fact]
    public void ScaledWidths_ShrinksFarSideAndExpandsNearSide()
    {
        var widths = DepthLayout.ScaledWidths(new[] { 100d, 100d, 100d }, 1, +1);
        Assert.Equal(85.333333, widths[0], 5);
        Assert.Equal(100, widths[1], 6);
        Assert.Equal(114.666667, widths[2], 5);
    }

    [Fact]
    public void ScaledWidths_EmptyInput_ReturnsEmpty()
    {
        Assert.Empty(DepthLayout.ScaledWidths(Array.Empty<double>(), 1, +1));
    }

    [Fact]
    public void LinePose_ZeroStrength_IsFlat()
    {
        var pose = DepthLayout.LinePose(0, 1, 1, -1);
        Assert.Equal(0, pose.YawDegrees);
        Assert.Equal(0, pose.PitchDegrees);
        Assert.Equal(1, pose.WidthInflation);
        Assert.Equal(1, pose.HeightInflation);
    }

    [Fact]
    public void LinePose_FullStrength_UsesDirectionalYaw()
    {
        var pose = DepthLayout.LinePose(1, +1, 0, 0);
        Assert.Equal(14, pose.YawDegrees, 6);
        Assert.Equal(0, pose.PitchDegrees, 6);
        Assert.Equal(1.25, pose.WidthInflation, 6);
        Assert.Equal(1.15, pose.HeightInflation, 6);

        var mirrored = DepthLayout.LinePose(1, -1, 0, 0);
        Assert.Equal(-14, mirrored.YawDegrees, 6);
    }

    [Fact]
    public void LinePose_AppliesClampedJitter()
    {
        var pose = DepthLayout.LinePose(1, +1, 1, -1);
        Assert.Equal(17, pose.YawDegrees, 6);
        Assert.Equal(-4, pose.PitchDegrees, 6);
        Assert.Equal(DepthLayout.LinePose(1, +1, 1, 1), DepthLayout.LinePose(1, +1, 4, 4));
    }
}
