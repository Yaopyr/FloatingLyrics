namespace FloatingLyrics.Core.Lyrics;

public class PerspectiveLayoutTests
{
    [Fact]
    public void Resolve_RandomSignFollowsDirectionRandom()
    {
        var positive = PerspectiveLayout.Resolve(
            20, 0, 0, 0.5, intensity: 0.5, directionRandom: 0.4, rollRandom: 0);
        var negative = PerspectiveLayout.Resolve(
            20, 0, 0, 0.5, intensity: 0.5, directionRandom: -0.4, rollRandom: 0);

        Assert.Equal(10, positive.YawDegrees, 9);
        Assert.Equal(-10, negative.YawDegrees, 9);
    }

    [Fact]
    public void PerspectiveDistanceFactor_MapsStrengthToRange()
    {
        Assert.Equal(3.0, PerspectiveLayout.PerspectiveDistanceFactor(0), 6);
        Assert.Equal(1.8, PerspectiveLayout.PerspectiveDistanceFactor(0.6), 6);
        Assert.Equal(1.0, PerspectiveLayout.PerspectiveDistanceFactor(1), 6);
    }
}
