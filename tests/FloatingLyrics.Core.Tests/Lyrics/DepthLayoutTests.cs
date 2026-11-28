namespace FloatingLyrics.Core.Lyrics;

public class DepthLayoutTests
{
    [Fact]
    public void LinePose_ZeroStrength_IsFlat()
    {
        var pose = DepthLayout.LinePose(0, 1, -1);
        Assert.Equal(0, pose.YawDegrees);
        Assert.Equal(0, pose.PitchDegrees);
        Assert.Equal(4000, pose.PerspectiveDistance);
        Assert.Equal(1, pose.WidthInflation);
        Assert.Equal(1, pose.HeightInflation);
    }

    [Fact]
    public void LinePose_FullStrength_UsesSpecifiedRanges()
    {
        var pose = DepthLayout.LinePose(1, 1, -1);
        Assert.Equal(7, pose.YawDegrees, 6);
        Assert.Equal(-5, pose.PitchDegrees, 6);
        Assert.Equal(900, pose.PerspectiveDistance, 6);
        Assert.Equal(1.18, pose.WidthInflation, 6);
        Assert.Equal(1.12, pose.HeightInflation, 6);
    }

    [Fact]
    public void UnitDepth_FullStrength_CoversNearAndFar()
    {
        var near = DepthLayout.UnitDepth(1, 1);
        Assert.Equal(1.06, near.Scale, 6);
        Assert.Equal(0.88, near.Opacity, 6);
        Assert.Equal(1.5, near.VerticalOffset, 6);

        var far = DepthLayout.UnitDepth(1, -1);
        Assert.Equal(0.94, far.Scale, 6);
        Assert.Equal(0.88, far.Opacity, 6);
        Assert.Equal(-1.5, far.VerticalOffset, 6);
    }

    [Fact]
    public void RandomInputs_AreClamped()
    {
        Assert.Equal(DepthLayout.LinePose(1, 1, 1), DepthLayout.LinePose(1, 4, 4));
    }
}
