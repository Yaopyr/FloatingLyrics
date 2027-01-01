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

    [Fact]
    public void NormalizeCursor_MapsTheVisibleRectToTheUnitSquareAndClamps()
    {
        // Rect (100, 50, 200, 60): centre (200, 80), half extents (100, 30).
        Assert.Equal((0.0, 0.0), PerspectiveLayout.NormalizeCursor(200, 80, 100, 50, 200, 60));
        Assert.Equal((1.0, 1.0), PerspectiveLayout.NormalizeCursor(300, 110, 100, 50, 200, 60));
        Assert.Equal((-1.0, -1.0), PerspectiveLayout.NormalizeCursor(100, 50, 100, 50, 200, 60));
        Assert.Equal((0.5, -0.5), PerspectiveLayout.NormalizeCursor(250, 65, 100, 50, 200, 60));

        // Outside the rect the value saturates at the edges.
        Assert.Equal((1.0, 1.0), PerspectiveLayout.NormalizeCursor(900, 900, 100, 50, 200, 60));
        Assert.Equal((-1.0, -1.0), PerspectiveLayout.NormalizeCursor(-900, -900, 100, 50, 200, 60));
    }

    [Fact]
    public void Proximity_IsOneInsideTheRectAndFadesSmoothlyOverTheInfluenceRadius()
    {
        // Rect (100, 50, 200, 60), influence radius 160 DIP.
        Assert.Equal(1.0, PerspectiveLayout.Proximity(200, 80, 100, 50, 200, 60));
        Assert.Equal(1.0, PerspectiveLayout.Proximity(300, 110, 100, 50, 200, 60));
        Assert.Equal(1.0, PerspectiveLayout.Proximity(100, 50, 100, 50, 200, 60));

        // Outside: t = distance / 160, proximity = 1 - smoothstep(t)
        // with smoothstep(t) = 3t² - 2t³.
        Assert.Equal(0.84375, PerspectiveLayout.Proximity(200, 50 - 40, 100, 50, 200, 60), 9);
        Assert.Equal(0.5, PerspectiveLayout.Proximity(200, 50 - 80, 100, 50, 200, 60), 9);
        Assert.Equal(0.15625, PerspectiveLayout.Proximity(200, 50 - 120, 100, 50, 200, 60), 9);

        // The distance is Euclidean: 48 across and 64 down is 80 away.
        Assert.Equal(0.5, PerspectiveLayout.Proximity(300 + 48, 110 + 64, 100, 50, 200, 60), 9);

        // Zero at the radius boundary and beyond it.
        Assert.Equal(0, PerspectiveLayout.Proximity(200, 50 - 160, 100, 50, 200, 60));
        Assert.Equal(0, PerspectiveLayout.Proximity(200, 50 - 161, 100, 50, 200, 60));
        Assert.Equal(0, PerspectiveLayout.Proximity(-5000, -5000, 100, 50, 200, 60));

        // Monotonic falloff while approaching the radius.
        var previous = 1.0;
        for (var distance = 1.0; distance <= 160; distance += 8)
        {
            var value = PerspectiveLayout.Proximity(200, 50 - distance, 100, 50, 200, 60);
            Assert.InRange(value, 0, 1);
            Assert.True(value < previous, $"Proximity must fall monotonically (d={distance}).");
            previous = value;
        }
    }

    [Fact]
    public void Compose_ZeroBase_AddsAtMostHalfTheSliderLimit()
    {
        var rest = PerspectiveLayout.RestPose(0.6);

        var right = PerspectiveLayout.Compose(rest, 30, 20, 1, 0, 1);
        Assert.Equal(15, right.YawDegrees, 9);
        Assert.Equal(0, right.PitchDegrees, 9);
        Assert.Equal(0, right.RollDegrees, 9);
        Assert.Equal(0.6, right.PerspectiveStrength, 9);

        var left = PerspectiveLayout.Compose(rest, 30, 20, -1, 0, 1);
        Assert.Equal(-15, left.YawDegrees, 9);

        var below = PerspectiveLayout.Compose(rest, 30, 20, 0, 1, 1);
        Assert.Equal(0, below.YawDegrees, 9);
        Assert.Equal(-10, below.PitchDegrees, 9);

        var above = PerspectiveLayout.Compose(rest, 30, 20, 0, -1, 1);
        Assert.Equal(10, above.PitchDegrees, 9);

        // Position and proximity both scale the increment.
        var scaled = PerspectiveLayout.Compose(rest, 30, 20, 0.5, 0, 0.5);
        Assert.Equal(3.75, scaled.YawDegrees, 9);

        // Out of range the base pose comes back untouched.
        var none = PerspectiveLayout.Compose(rest, 30, 20, 0.8, -0.6, 0);
        Assert.Equal(rest, none);

        // Normalised coordinates saturate at [-1, 1].
        Assert.Equal(right.YawDegrees, PerspectiveLayout.Compose(rest, 30, 20, 5, 0, 1).YawDegrees, 9);
        Assert.Equal(above.PitchDegrees, PerspectiveLayout.Compose(rest, 30, 20, 0, -5, 1).PitchDegrees, 9);
    }

    [Fact]
    public void Compose_WithZeroBase_StaysWithinHalfTheSliderLimitForEveryDirection()
    {
        var rest = PerspectiveLayout.RestPose(0.8);
        for (var i = -10; i <= 10; i++)
        {
            for (var j = -10; j <= 10; j++)
            {
                var pose = PerspectiveLayout.Compose(rest, 30, 20, i / 10.0, j / 10.0, 1);
                Assert.InRange(pose.YawDegrees, -15 - 1e-9, 15 + 1e-9);
                Assert.InRange(pose.PitchDegrees, -10 - 1e-9, 10 + 1e-9);
                Assert.Equal(0, pose.RollDegrees, 9);
                Assert.Equal(0.8, pose.PerspectiveStrength, 9);
            }
        }
    }

    [Fact]
    public void Compose_WithARandomBase_ClampsTheTotalAngleTo150PercentAndKeepsRollAndStrength()
    {
        var basePose = new PerspectivePose(50, -30, 7, 0.45);

        // yawMax 40 -> span +-20, total limit +-60; pitchMax 20 -> span +-10, total limit +-30.
        var pushed = PerspectiveLayout.Compose(basePose, 40, 20, 1, 1, 1);
        Assert.Equal(60, pushed.YawDegrees, 9);
        Assert.Equal(-30, pushed.PitchDegrees, 9);
        Assert.Equal(7, pushed.RollDegrees, 9);
        Assert.Equal(0.45, pushed.PerspectiveStrength, 9);

        var pulledBack = PerspectiveLayout.Compose(basePose, 40, 20, -1, -1, 1);
        Assert.Equal(30, pulledBack.YawDegrees, 9);
        Assert.Equal(-20, pulledBack.PitchDegrees, 9);
        Assert.Equal(7, pulledBack.RollDegrees, 9);
        Assert.Equal(0.45, pulledBack.PerspectiveStrength, 9);
    }

    [Fact]
    public void ParallaxPose_MapsTheCursorInsideTheRectAndFadesOutside()
    {
        var rest = PerspectiveLayout.RestPose(0.6);

        // Rect (100, 50, 200, 60): centre (200, 80).
        var centre = PerspectiveLayout.ParallaxPose(rest, 30, 20, 200, 80, 100, 50, 200, 60);
        Assert.Equal(rest, centre);

        var rightEdge = PerspectiveLayout.ParallaxPose(rest, 30, 20, 300, 80, 100, 50, 200, 60);
        Assert.Equal(15, rightEdge.YawDegrees, 9);
        Assert.Equal(0, rightEdge.PitchDegrees, 9);

        // 80 DIP below the bottom edge: proximity 0.5, vertical clamps to +1.
        var below = PerspectiveLayout.ParallaxPose(rest, 30, 20, 200, 110 + 80, 100, 50, 200, 60);
        Assert.Equal(0, below.YawDegrees, 9);
        Assert.Equal(-5, below.PitchDegrees, 9);

        // Just inside the right border: proximity is still 1.
        var nearRight = PerspectiveLayout.ParallaxPose(rest, 30, 20, 299, 80, 100, 50, 200, 60);
        Assert.Equal(15 * 99 / 100.0, nearRight.YawDegrees, 9);

        // Beyond the 160 DIP radius the line is flat again.
        Assert.Equal(rest, PerspectiveLayout.ParallaxPose(rest, 30, 20, 300 + 161, 80, 100, 50, 200, 60));
        Assert.Equal(rest, PerspectiveLayout.ParallaxPose(rest, 30, 20, 200, 110 + 160, 100, 50, 200, 60));
    }

    [Fact]
    public void EnvelopePoses_CoversTheReachableMatrixBoxAroundTheBase()
    {
        var basePose = new PerspectivePose(10, -6, 5, 0.5);

        // yawMax 40 -> +-20 span, total limit +-60; pitchMax 20 -> +-10 span, limit +-30.
        var poses = PerspectiveLayout.EnvelopePoses(basePose, 40, 20);

        Assert.NotEmpty(poses);
        Assert.Contains(poses, pose => Near(pose, new PerspectivePose(-10, -16, 5, 0.5)));
        Assert.Contains(poses, pose => Near(pose, new PerspectivePose(-10, 4, 5, 0.5)));
        Assert.Contains(poses, pose => Near(pose, new PerspectivePose(30, -16, 5, 0.5)));
        Assert.Contains(poses, pose => Near(pose, new PerspectivePose(30, 4, 5, 0.5)));
        Assert.Contains(poses, pose => Near(pose, basePose));
        Assert.All(poses, pose =>
        {
            Assert.InRange(pose.YawDegrees, -10 - 1e-9, 30 + 1e-9);
            Assert.InRange(pose.PitchDegrees, -16 - 1e-9, 4 + 1e-9);
            Assert.Equal(5, pose.RollDegrees, 9);
            Assert.Equal(0.5, pose.PerspectiveStrength, 9);
        });
    }

    [Fact]
    public void EnvelopePoses_ClampsAtThe150PercentTotalLimit()
    {
        var basePose = new PerspectivePose(55, -28, 3, 0.8);

        // yawMax 40 -> span 20, limit +-60 (55 + 20 would pass it);
        // pitchMax 20 -> span 10, limit +-30 (-28 - 10 would pass it).
        var poses = PerspectiveLayout.EnvelopePoses(basePose, 40, 20);

        Assert.All(poses, pose =>
        {
            Assert.InRange(pose.YawDegrees, 35 - 1e-9, 60 + 1e-9);
            Assert.InRange(pose.PitchDegrees, -30 - 1e-9, -18 + 1e-9);
        });
        Assert.Contains(poses, pose => Math.Abs(pose.YawDegrees - 60) < 1e-9);
        Assert.Contains(poses, pose => Math.Abs(pose.PitchDegrees + 30) < 1e-9);
        Assert.Contains(poses, pose => Near(pose, basePose));
    }

    [Fact]
    public void EnvelopePoses_WithZeroBase_StaysWithinHalfTheSliderLimit()
    {
        var poses = PerspectiveLayout.EnvelopePoses(PerspectiveLayout.RestPose(0.9), 30, 20);

        Assert.All(poses, pose =>
        {
            Assert.InRange(pose.YawDegrees, -15 - 1e-9, 15 + 1e-9);
            Assert.InRange(pose.PitchDegrees, -10 - 1e-9, 10 + 1e-9);
            Assert.Equal(0.9, pose.PerspectiveStrength, 9);
        });
        Assert.Contains(poses, pose => Math.Abs(pose.YawDegrees + 15) < 1e-9 && Math.Abs(pose.PitchDegrees + 10) < 1e-9);
        Assert.Contains(poses, pose => Math.Abs(pose.YawDegrees - 15) < 1e-9 && Math.Abs(pose.PitchDegrees - 10) < 1e-9);
    }

    private static bool Near(PerspectivePose pose, PerspectivePose expected) =>
        Math.Abs(pose.YawDegrees - expected.YawDegrees) < 1e-9
        && Math.Abs(pose.PitchDegrees - expected.PitchDegrees) < 1e-9
        && Math.Abs(pose.RollDegrees - expected.RollDegrees) < 1e-9
        && Math.Abs(pose.PerspectiveStrength - expected.PerspectiveStrength) < 1e-9;
}
