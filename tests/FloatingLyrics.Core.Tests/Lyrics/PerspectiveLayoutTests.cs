using FloatingLyrics.Core.Config;

namespace FloatingLyrics.Core.Lyrics;

public class PerspectiveLayoutTests
{
    [Fact]
    public void Resolve_ZeroCaps_ReturnsFlatPose()
    {
        var pose = PerspectiveLayout.Resolve(0, 0, 0, 0, PerspectiveDirection.Random, 1, 1, 1);
        Assert.Equal(0, pose.YawDegrees);
        Assert.Equal(0, pose.PitchDegrees);
        Assert.Equal(0, pose.RollDegrees);
        Assert.Equal(0, pose.PerspectiveStrength);
    }

    [Fact]
    public void Resolve_AppliesIntensityAndDirection()
    {
        var pose = PerspectiveLayout.Resolve(
            20, 10, 4, 0.8, PerspectiveDirection.LeftFarRightNear, 0.5, -1, 0.5);
        Assert.Equal(-10, pose.YawDegrees, 6);
        Assert.Equal(-5, pose.PitchDegrees, 6);
        Assert.Equal(1, pose.RollDegrees, 6);
        Assert.Equal(0.4, pose.PerspectiveStrength, 6);
    }

    [Fact]
    public void Resolve_RightFarLeftNear_MirrorsYaw()
    {
        var pose = PerspectiveLayout.Resolve(
            20, 0, 0, 0.5, PerspectiveDirection.RightFarLeftNear, 1, 1, 0);
        Assert.Equal(20, pose.YawDegrees, 6);
    }

    [Fact]
    public void Resolve_RandomDirection_UsesRandomSign()
    {
        var left = PerspectiveLayout.Resolve(
            20, 0, 0, 0.5, PerspectiveDirection.Random, 1, 0.4, 0);
        var right = PerspectiveLayout.Resolve(
            20, 0, 0, 0.5, PerspectiveDirection.Random, 1, -0.4, 0);
        Assert.Equal(20, left.YawDegrees, 6);
        Assert.Equal(-20, right.YawDegrees, 6);
    }

    [Fact]
    public void Resolve_ClampsIntensity()
    {
        var pose = PerspectiveLayout.Resolve(
            20, 10, 4, 1, PerspectiveDirection.LeftFarRightNear, 5, 0, -5);
        Assert.Equal(-20, pose.YawDegrees, 6);
        Assert.Equal(-10, pose.PitchDegrees, 6);
        Assert.Equal(-4, pose.RollDegrees, 6);
        Assert.Equal(1, pose.PerspectiveStrength, 6);
    }

    [Fact]
    public void PerspectiveDistanceFactor_MapsStrengthToRange()
    {
        Assert.Equal(3.0, PerspectiveLayout.PerspectiveDistanceFactor(0), 6);
        Assert.Equal(1.8, PerspectiveLayout.PerspectiveDistanceFactor(0.6), 6);
        Assert.Equal(1.0, PerspectiveLayout.PerspectiveDistanceFactor(1), 6);
    }
}
