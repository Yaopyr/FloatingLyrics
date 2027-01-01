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
    public void Proximity_IsOneInsideTheRecognitionCircleAndZeroOutside()
    {
        // Rect (100, 50, 200, 60): centre (200, 80), circle diameter 200 -> radius 100.
        Assert.Equal(1.0, PerspectiveLayout.Proximity(200, 80, 100, 50, 200, 60));
        Assert.Equal(1.0, PerspectiveLayout.Proximity(300, 80, 100, 50, 200, 60));
        Assert.Equal(1.0, PerspectiveLayout.Proximity(100, 80, 100, 50, 200, 60));
        Assert.Equal(1.0, PerspectiveLayout.Proximity(200, 180, 100, 50, 200, 60));
        Assert.Equal(1.0, PerspectiveLayout.Proximity(200, 50, 100, 50, 200, 60));

        // Just outside the circle is already zero: no feathering band.
        Assert.Equal(0.0, PerspectiveLayout.Proximity(200, 180.01, 100, 50, 200, 60));
        Assert.Equal(0.0, PerspectiveLayout.Proximity(300.01, 80, 100, 50, 200, 60));
        Assert.Equal(0.0, PerspectiveLayout.Proximity(-5000, -5000, 100, 50, 200, 60));

        // The rect corners lie outside the circle: distance sqrt(100^2 + 30^2) > 100.
        Assert.Equal(0.0, PerspectiveLayout.Proximity(100, 50, 100, 50, 200, 60));

        // Points on the circle count as inside; Euclidean distance is used.
        Assert.Equal(1.0, PerspectiveLayout.Proximity(200 + 60, 80 + 80, 100, 50, 200, 60));
        Assert.Equal(0.0, PerspectiveLayout.Proximity(200 + 60, 80 + 81, 100, 50, 200, 60));

        // No minimum diameter: a short lyric has a correspondingly small circle.
        Assert.Equal(1.0, PerspectiveLayout.Proximity(120 + 20, 80, 100, 50, 40, 60));
        Assert.Equal(0.0, PerspectiveLayout.Proximity(120 + 21, 80, 100, 50, 40, 60));
    }

    [Fact]
    public void Compose_ZeroBase_AddsAtMost30PercentOfTheSliderLimit()
    {
        Assert.Equal(0.3, PerspectiveLayout.DefaultMouseDeltaRatio, 12);
        Assert.Equal(0.1, PerspectiveLayout.MinMouseDeltaRatio, 12);
        Assert.Equal(1.0, PerspectiveLayout.MaxMouseDeltaRatio, 12);
        var rest = PerspectiveLayout.RestPose(0.6);

        var right = PerspectiveLayout.Compose(rest, 30, 20, 1, 0, 1);
        Assert.Equal(9, right.YawDegrees, 9);
        Assert.Equal(0, right.PitchDegrees, 9);
        Assert.Equal(0, right.RollDegrees, 9);
        Assert.Equal(0.6, right.PerspectiveStrength, 9);

        var left = PerspectiveLayout.Compose(rest, 30, 20, -1, 0, 1);
        Assert.Equal(-9, left.YawDegrees, 9);

        var below = PerspectiveLayout.Compose(rest, 30, 20, 0, 1, 1);
        Assert.Equal(0, below.YawDegrees, 9);
        Assert.Equal(-6, below.PitchDegrees, 9);

        var above = PerspectiveLayout.Compose(rest, 30, 20, 0, -1, 1);
        Assert.Equal(6, above.PitchDegrees, 9);

        // Position and proximity both scale the increment.
        var scaled = PerspectiveLayout.Compose(rest, 30, 20, 0.5, 0, 0.5);
        Assert.Equal(2.25, scaled.YawDegrees, 9);

        // Out of range the base pose comes back untouched.
        var none = PerspectiveLayout.Compose(rest, 30, 20, 0.8, -0.6, 0);
        Assert.Equal(rest, none);

        // Normalised coordinates saturate at [-1, 1].
        Assert.Equal(right.YawDegrees, PerspectiveLayout.Compose(rest, 30, 20, 5, 0, 1).YawDegrees, 9);
        Assert.Equal(above.PitchDegrees, PerspectiveLayout.Compose(rest, 30, 20, 0, -5, 1).PitchDegrees, 9);
    }

    [Fact]
    public void Compose_WithZeroBase_StaysWithin30PercentOfTheSliderLimitForEveryDirection()
    {
        var rest = PerspectiveLayout.RestPose(0.8);
        for (var i = -10; i <= 10; i++)
        {
            for (var j = -10; j <= 10; j++)
            {
                var pose = PerspectiveLayout.Compose(rest, 30, 20, i / 10.0, j / 10.0, 1);
                Assert.InRange(pose.YawDegrees, -9 - 1e-9, 9 + 1e-9);
                Assert.InRange(pose.PitchDegrees, -6 - 1e-9, 6 + 1e-9);
                Assert.Equal(0, pose.RollDegrees, 9);
                Assert.Equal(0.8, pose.PerspectiveStrength, 9);
            }
        }
    }

    [Theory]
    [InlineData(30, 20)]
    [InlineData(60, 40)]
    public void Compose_WithRandomBaseAtTheSliderLimit_RespondsInAllFourDirections(
        double yawMax,
        double pitchMax)
    {
        // A random base pose can land right on the slider limit (yaw on either
        // sign, pitch always negative). The 30% increment still moves it both
        // ways on both axes, staying inside the 1.5x total ceiling.
        var basePose = new PerspectivePose(yawMax, -pitchMax, 7, 0.45);

        var right = PerspectiveLayout.Compose(basePose, yawMax, pitchMax, 1, 0, 1);
        var left = PerspectiveLayout.Compose(basePose, yawMax, pitchMax, -1, 0, 1);
        var below = PerspectiveLayout.Compose(basePose, yawMax, pitchMax, 0, 1, 1);
        var above = PerspectiveLayout.Compose(basePose, yawMax, pitchMax, 0, -1, 1);

        // Positive cursor side pushes yaw from the limit up to 1.3x; the other
        // side pulls it back down to 0.7x.
        Assert.Equal(yawMax * 1.3, right.YawDegrees, 9);
        Assert.Equal(yawMax * 0.7, left.YawDegrees, 9);
        Assert.True(right.YawDegrees > basePose.YawDegrees);
        Assert.True(left.YawDegrees < basePose.YawDegrees);
        Assert.Equal(basePose.PitchDegrees, right.PitchDegrees, 9);
        Assert.Equal(basePose.PitchDegrees, left.PitchDegrees, 9);

        // Pitch is always negative in the random pose: above lifts it to 0.7x
        // of the limit, below pushes it to the -1.3x extreme.
        Assert.Equal(-pitchMax * 0.7, above.PitchDegrees, 9);
        Assert.Equal(-pitchMax * 1.3, below.PitchDegrees, 9);
        Assert.True(above.PitchDegrees > basePose.PitchDegrees);
        Assert.True(below.PitchDegrees < basePose.PitchDegrees);
        Assert.Equal(basePose.YawDegrees, above.YawDegrees, 9);
        Assert.Equal(basePose.YawDegrees, below.YawDegrees, 9);

        foreach (var pose in new[] { right, left, above, below })
        {
            Assert.Equal(basePose.RollDegrees, pose.RollDegrees, 9);
            Assert.Equal(basePose.PerspectiveStrength, pose.PerspectiveStrength, 9);
            Assert.InRange(pose.YawDegrees, -yawMax * 1.5 - 1e-9, yawMax * 1.5 + 1e-9);
            Assert.InRange(pose.PitchDegrees, -pitchMax * 1.5 - 1e-9, pitchMax * 1.5 + 1e-9);
        }
    }

    [Theory]
    [InlineData(30, 20)]
    [InlineData(60, 40)]
    public void Compose_WithRandomBaseNearTheSliderLimit_StaysInsideThe150PercentCeiling(
        double yawMax,
        double pitchMax)
    {
        var basePose = new PerspectivePose(0.9 * yawMax, -0.9 * pitchMax, 5, 0.7);

        Assert.Equal(1.2 * yawMax, PerspectiveLayout.Compose(basePose, yawMax, pitchMax, 1, 0, 1).YawDegrees, 9);
        Assert.Equal(0.6 * yawMax, PerspectiveLayout.Compose(basePose, yawMax, pitchMax, -1, 0, 1).YawDegrees, 9);
        Assert.Equal(-0.6 * pitchMax, PerspectiveLayout.Compose(basePose, yawMax, pitchMax, 0, -1, 1).PitchDegrees, 9);
        Assert.Equal(-1.2 * pitchMax, PerspectiveLayout.Compose(basePose, yawMax, pitchMax, 0, 1, 1).PitchDegrees, 9);

        for (var i = -10; i <= 10; i++)
        {
            for (var j = -10; j <= 10; j++)
            {
                var pose = PerspectiveLayout.Compose(basePose, yawMax, pitchMax, i / 10.0, j / 10.0, 1);
                Assert.InRange(pose.YawDegrees, -yawMax * 1.5 - 1e-9, yawMax * 1.5 + 1e-9);
                Assert.InRange(pose.PitchDegrees, -pitchMax * 1.5 - 1e-9, pitchMax * 1.5 + 1e-9);
                Assert.Equal(basePose.RollDegrees, pose.RollDegrees, 9);
                Assert.Equal(basePose.PerspectiveStrength, pose.PerspectiveStrength, 9);
            }
        }
    }

    [Fact]
    public void Compose_WithARandomBase_ClampsAtTheDynamicCeilingAndKeepsRollAndStrength()
    {
        var basePose = new PerspectivePose(50, -30, 7, 0.45);

        // yawMax 40, ratio 0.3 -> span +-12, ceiling (1 + 0.3) * 40 = +-52;
        // pitchMax 20 -> span +-6, ceiling +-26.
        var pushed = PerspectiveLayout.Compose(basePose, 40, 20, 1, 1, 1);
        Assert.Equal(52, pushed.YawDegrees, 9);
        Assert.Equal(-26, pushed.PitchDegrees, 9);
        Assert.Equal(7, pushed.RollDegrees, 9);
        Assert.Equal(0.45, pushed.PerspectiveStrength, 9);

        // Pulling back stays inside the ceiling and reaches the unclamped values.
        var pulledBack = PerspectiveLayout.Compose(basePose, 40, 20, -1, -1, 1);
        Assert.Equal(38, pulledBack.YawDegrees, 9);
        Assert.Equal(-24, pulledBack.PitchDegrees, 9);
        Assert.Equal(7, pulledBack.RollDegrees, 9);
        Assert.Equal(0.45, pulledBack.PerspectiveStrength, 9);
    }

    [Theory]
    [InlineData(0.1)]
    [InlineData(1.0)]
    public void Compose_UsesTheConfiguredMouseDeltaRatio(double ratio)
    {
        var rest = PerspectiveLayout.RestPose(0.7);
        var right = PerspectiveLayout.Compose(rest, 30, 20, 1, 0, 1, ratio);
        var below = PerspectiveLayout.Compose(rest, 30, 20, 0, 1, 1, ratio);
        Assert.Equal(30 * ratio, right.YawDegrees, 9);
        Assert.Equal(-20 * ratio, below.PitchDegrees, 9);

        // Dual stack: a random base at the slider limit plus the full increment
        // reaches (1 + ratio) times the limit in every direction.
        var basePose = new PerspectivePose(30, -20, 4, 0.7);
        var pushed = PerspectiveLayout.Compose(basePose, 30, 20, 1, 1, 1, ratio);
        var pulled = PerspectiveLayout.Compose(basePose, 30, 20, -1, -1, 1, ratio);
        Assert.Equal(30 * (1 + ratio), pushed.YawDegrees, 9);
        Assert.Equal(-20 * (1 + ratio), pushed.PitchDegrees, 9);
        Assert.Equal(30 * (1 - ratio), pulled.YawDegrees, 9);
        Assert.Equal(-20 * (1 - ratio), pulled.PitchDegrees, 9);
        Assert.Equal(4, pushed.RollDegrees, 9);
        Assert.Equal(0.7, pushed.PerspectiveStrength, 9);
    }

    [Fact]
    public void ParallaxPose_MapsTheCursorInsideTheCircleAndIsFlatOutside()
    {
        var rest = PerspectiveLayout.RestPose(0.6);

        // Rect (100, 50, 200, 60): centre (200, 80), circle radius 100.
        var centre = PerspectiveLayout.ParallaxPose(rest, 30, 20, 200, 80, 100, 50, 200, 60);
        Assert.Equal(rest, centre);

        var rightEdge = PerspectiveLayout.ParallaxPose(rest, 30, 20, 300, 80, 100, 50, 200, 60);
        Assert.Equal(9, rightEdge.YawDegrees, 9);
        Assert.Equal(0, rightEdge.PitchDegrees, 9);

        // Bottom of the circle: 80 DIP below the rect centre is inside the
        // circle (radius 100), so proximity is 1 and vertical clamps to +1.
        var below = PerspectiveLayout.ParallaxPose(rest, 30, 20, 200, 160, 100, 50, 200, 60);
        Assert.Equal(0, below.YawDegrees, 9);
        Assert.Equal(-6, below.PitchDegrees, 9);

        // Just inside the right border.
        var nearRight = PerspectiveLayout.ParallaxPose(rest, 30, 20, 299, 80, 100, 50, 200, 60);
        Assert.Equal(9 * 99 / 100.0, nearRight.YawDegrees, 9);

        // Just outside the circle is already flat, including the rect corners
        // which lie outside the circle.
        Assert.Equal(rest, PerspectiveLayout.ParallaxPose(rest, 30, 20, 301, 80, 100, 50, 200, 60));
        Assert.Equal(rest, PerspectiveLayout.ParallaxPose(rest, 30, 20, 200, 181, 100, 50, 200, 60));
        Assert.Equal(rest, PerspectiveLayout.ParallaxPose(rest, 30, 20, 100, 50, 100, 50, 200, 60));
    }

    [Fact]
    public void ParallaxPose_HasNoMinimumCircleDiameter()
    {
        var rest = PerspectiveLayout.RestPose(0.6);

        // Rect (100, 50, 40, 60): centre (120, 80), circle radius 20.
        var onEdge = PerspectiveLayout.ParallaxPose(rest, 30, 20, 140, 80, 100, 50, 40, 60);
        Assert.Equal(9, onEdge.YawDegrees, 9);
        var outside = PerspectiveLayout.ParallaxPose(rest, 30, 20, 141, 80, 100, 50, 40, 60);
        Assert.Equal(rest, outside);
    }

    [Fact]
    public void ParallaxPose_WithARandomBase_AddsOnTopAndReturnsToTheRandomBaseWhenFar()
    {
        var basePose = new PerspectivePose(12, -7, 5, 0.42);

        // Rect (100, 50, 200, 60): right edge -> +30% * yaw limit on top of 12.
        var near = PerspectiveLayout.ParallaxPose(basePose, 30, 20, 300, 80, 100, 50, 200, 60);
        Assert.Equal(12 + 9, near.YawDegrees, 9);
        Assert.Equal(-7, near.PitchDegrees, 9);
        Assert.Equal(5, near.RollDegrees, 9);
        Assert.Equal(0.42, near.PerspectiveStrength, 9);

        // Outside the recognition circle the pose is the random base again,
        // not the flat zero pose.
        var far = PerspectiveLayout.ParallaxPose(basePose, 30, 20, 301, 80, 100, 50, 200, 60);
        Assert.Equal(basePose, far);
    }

    [Fact]
    public void SwitchCombinations_BasePoseAndMouseCompositionMatchTheSwitchStates()
    {
        const double yawMax = 30;
        const double pitchMax = 20;
        const double rollMax = 15;
        const double strength = 0.8;
        const double intensity = 0.8;
        const double direction = 0.6;
        const double rollRandom = -0.4;
        const double horizontal = 0.5;
        const double vertical = -0.5;
        const double proximity = 0.5;

        var randomBase = PerspectiveLayout.Resolve(
            yawMax, pitchMax, rollMax, strength, intensity, direction, rollRandom);

        // The random base keeps strength = configured * random intensity t, a
        // sign-following yaw, a negative pitch and the rolled tilt.
        Assert.Equal(strength * intensity, randomBase.PerspectiveStrength, 9);
        Assert.Equal(yawMax * intensity, randomBase.YawDegrees, 9);
        Assert.Equal(-pitchMax * intensity, randomBase.PitchDegrees, 9);
        Assert.Equal(rollMax * intensity * rollRandom, randomBase.RollDegrees, 9);

        // Both switches off: flat zero pose, no mouse increment.
        var offOff = default(PerspectivePose);
        Assert.Equal(0, offOff.YawDegrees, 9);
        Assert.Equal(0, offOff.PitchDegrees, 9);
        Assert.Equal(0, offOff.RollDegrees, 9);
        Assert.Equal(0, offOff.PerspectiveStrength, 9);

        // Random 3D only: the resolved pose is final, the mouse switch is off.
        Assert.Equal(new PerspectivePose(30 * 0.8, -20 * 0.8, 15 * 0.8 * -0.4, 0.8 * 0.8), randomBase);

        // Mouse parallax only: the zero-angle rest pose keeps the configured
        // strength and the mouse adds at most 30% of the slider limit per axis.
        var parallaxOnlyBase = PerspectiveLayout.RestPose(strength);
        Assert.Equal(new PerspectivePose(0, 0, 0, strength), parallaxOnlyBase);
        var parallaxOnly = PerspectiveLayout.Compose(
            parallaxOnlyBase, yawMax, pitchMax, horizontal, vertical, proximity);
        Assert.Equal(horizontal * 0.3 * yawMax * proximity, parallaxOnly.YawDegrees, 9);
        Assert.Equal(-vertical * 0.3 * pitchMax * proximity, parallaxOnly.PitchDegrees, 9);
        Assert.Equal(0, parallaxOnly.RollDegrees, 9);
        Assert.Equal(strength, parallaxOnly.PerspectiveStrength, 9);

        // Both switches on: the same random base plus the same mouse increment,
        // with roll and strength untouched by the mouse.
        var both = PerspectiveLayout.Compose(
            randomBase, yawMax, pitchMax, horizontal, vertical, proximity);
        Assert.Equal(randomBase.YawDegrees + horizontal * 0.3 * yawMax * proximity, both.YawDegrees, 9);
        Assert.Equal(randomBase.PitchDegrees - vertical * 0.3 * pitchMax * proximity, both.PitchDegrees, 9);
        Assert.Equal(randomBase.RollDegrees, both.RollDegrees, 9);
        Assert.Equal(randomBase.PerspectiveStrength, both.PerspectiveStrength, 9);
        Assert.InRange(both.YawDegrees, -yawMax * 1.5, yawMax * 1.5);
        Assert.InRange(both.PitchDegrees, -pitchMax * 1.5, pitchMax * 1.5);
    }

    [Fact]
    public void EnvelopePoses_CoversTheComposedExtremeAtMaximumSlidersFromEitherYawSign()
    {
        foreach (var direction in new[] { 1.0, -1.0 })
        {
            var basePose = PerspectiveLayout.Resolve(60, 40, 20, 1, intensity: 1, direction, rollRandom: 1);
            Assert.Equal(60 * direction, basePose.YawDegrees, 9);
            Assert.Equal(-40, basePose.PitchDegrees, 9);
            Assert.Equal(20, basePose.RollDegrees, 9);
            Assert.Equal(1, basePose.PerspectiveStrength, 9);

            var extreme = PerspectiveLayout.Compose(basePose, 60, 40, direction, 1, 1);
            Assert.Equal(78 * direction, extreme.YawDegrees, 9);
            Assert.Equal(-52, extreme.PitchDegrees, 9);
            Assert.Equal(20, extreme.RollDegrees, 9);
            Assert.Equal(1, extreme.PerspectiveStrength, 9);

            var poses = PerspectiveLayout.EnvelopePoses(basePose, 60, 40, 600, 1200, 400);
            Assert.Contains(poses, pose => Near(pose, extreme));
            Assert.Contains(poses, pose => Near(pose, basePose));
            Assert.All(poses, pose =>
            {
                Assert.InRange(pose.YawDegrees, -78 - 1e-9, 78 + 1e-9);
                Assert.InRange(pose.PitchDegrees, -52 - 1e-9, 52 + 1e-9);
                Assert.Equal(20, pose.RollDegrees, 9);
                Assert.Equal(1, pose.PerspectiveStrength, 9);
            });
        }
    }

    [Fact]
    public void EnvelopePoses_CoversTheReachableMatrixBoxAroundTheBase()
    {
        var basePose = new PerspectivePose(10, -6, 5, 0.5);

        // yawMax 40 -> +-12 span, total limit +-60; pitchMax 20 -> +-6 span, limit +-30.
        var poses = PerspectiveLayout.EnvelopePoses(basePose, 40, 20, 400, 800, 300);

        Assert.NotEmpty(poses);
        Assert.Contains(poses, pose => Near(pose, new PerspectivePose(-2, -12, 5, 0.5)));
        Assert.Contains(poses, pose => Near(pose, new PerspectivePose(-2, 0, 5, 0.5)));
        Assert.Contains(poses, pose => Near(pose, new PerspectivePose(22, -12, 5, 0.5)));
        Assert.Contains(poses, pose => Near(pose, new PerspectivePose(22, 0, 5, 0.5)));
        Assert.Contains(poses, pose => Near(pose, basePose));
        Assert.All(poses, pose =>
        {
            Assert.InRange(pose.YawDegrees, -2 - 1e-9, 22 + 1e-9);
            Assert.InRange(pose.PitchDegrees, -12 - 1e-9, 0 + 1e-9);
            Assert.Equal(5, pose.RollDegrees, 9);
            Assert.Equal(0.5, pose.PerspectiveStrength, 9);
        });
    }

    [Fact]
    public void EnvelopePoses_ClampsAtTheDynamicTotalCeiling()
    {
        var basePose = new PerspectivePose(55, -28, 3, 0.8);

        // yawMax 40, ratio 0.3 -> span 12, ceiling (1 + 0.3) * 40 = 52 (55 + 12
        // would pass it); pitchMax 20 -> span 6, ceiling -26 (-28 would already
        // pass it, so the base pitch clamps to -26 before its +-6 box).
        var poses = PerspectiveLayout.EnvelopePoses(basePose, 40, 20, 400, 800, 300);

        Assert.All(poses, pose =>
        {
            Assert.InRange(pose.YawDegrees, 40 - 1e-9, 52 + 1e-9);
            Assert.InRange(pose.PitchDegrees, -26 - 1e-9, -20 + 1e-9);
        });
        Assert.Contains(poses, pose => Math.Abs(pose.YawDegrees - 52) < 1e-9);
        Assert.Contains(poses, pose => Math.Abs(pose.PitchDegrees + 26) < 1e-9);
        Assert.Contains(poses, pose => Near(pose, new PerspectivePose(52, -26, 3, 0.8)));
    }

    [Theory]
    [InlineData(0.1)]
    [InlineData(1.0)]
    public void EnvelopeAndStep_ScaleWithTheConfiguredMouseDeltaRatio(double ratio)
    {
        var basePose = PerspectiveLayout.Resolve(60, 40, 20, 1, 1, 1, 1);
        var poses = PerspectiveLayout.EnvelopePoses(basePose, 60, 40, 600, 1200, 400, ratio);
        var maxYaw = 60 * (1 + ratio);
        var minPitch = -40 * (1 + ratio);

        Assert.Contains(poses, pose => Near(pose, new PerspectivePose(maxYaw, minPitch, 20, 1)));
        Assert.All(poses, pose =>
        {
            Assert.InRange(pose.YawDegrees, 60 * (1 - ratio) - 1e-9, maxYaw + 1e-9);
            Assert.InRange(pose.PitchDegrees, minPitch - 1e-9, -40 * (1 - ratio) + 1e-9);
        });

        // The reachable yaw box is 2 * ratio * 60 wide, split into 32 steps.
        Assert.Equal(120 * ratio / 32, PerspectiveLayout.EnvelopeAngularStepDegrees(basePose, 60, 40, ratio), 9);
    }

    [Fact]
    public void EnvelopePoses_IncludesTheEyeClearanceSwitchCurve()
    {
        // Flat base at max strength: the strength distance is perspectiveWidth
        // (50), and the eye-clearance floor takes over once the 1.15x half
        // depth reaches it. With a 400 half-height that switch sits at
        // pitch = asin(50 / (1.15 * 400)), well inside the pitchMax 24 -> +-7.2
        // degree box.
        var basePose = PerspectiveLayout.RestPose(1);
        var poses = PerspectiveLayout.EnvelopePoses(basePose, 30, 24, 50, 400, 800);
        var expectedPitch = Math.Asin(50.0 / (1.15 * 400)) * 180 / Math.PI;

        Assert.Contains(poses, pose =>
            Math.Abs(pose.YawDegrees) < 1e-9
            && Math.Abs(pose.PitchDegrees - expectedPitch) < 1e-9);
        Assert.Contains(poses, pose =>
            Math.Abs(pose.YawDegrees) < 1e-9
            && Math.Abs(pose.PitchDegrees + expectedPitch) < 1e-9);
    }

    [Fact]
    public void EnvelopePoses_IncludesZeroAngleRowsInsideAnAsymmetricBox()
    {
        // Base yaw 5 with a 30 degree slider gives the box [-4, 14]; the 33
        // grid samples do not land on zero, yet the zero rows are where the
        // eye-clearance floor turns and a peak can sit.
        var basePose = new PerspectivePose(5, 0, 0, 0.6);
        var poses = PerspectiveLayout.EnvelopePoses(basePose, 30, 20, 300, 600, 400);

        Assert.Contains(poses, pose => Math.Abs(pose.YawDegrees) < 1e-9);
        Assert.Contains(poses, pose => Math.Abs(pose.PitchDegrees) < 1e-9);
        Assert.All(poses, pose => Assert.InRange(pose.YawDegrees, -4 - 1e-9, 14 + 1e-9));
        Assert.All(poses, pose => Assert.InRange(pose.PitchDegrees, -6 - 1e-9, 6 + 1e-9));
    }

    [Fact]
    public void EnvelopeAngularStepDegrees_ReportsTheLargestGridStep()
    {
        // Flat base, max 60/40 sliders: yaw box [-18, 18], pitch box [-12, 12];
        // 33 samples per axis means 32 steps, so the largest step is 36 / 32 degrees.
        var step = PerspectiveLayout.EnvelopeAngularStepDegrees(PerspectiveLayout.RestPose(1), 60, 40);
        Assert.Equal(36.0 / 32, step, 9);
    }

    [Fact]
    public void EnvelopePoses_WithZeroBase_StaysWithin30PercentOfTheSliderLimit()
    {
        var poses = PerspectiveLayout.EnvelopePoses(PerspectiveLayout.RestPose(0.9), 30, 20, 300, 600, 300);

        Assert.All(poses, pose =>
        {
            Assert.InRange(pose.YawDegrees, -9 - 1e-9, 9 + 1e-9);
            Assert.InRange(pose.PitchDegrees, -6 - 1e-9, 6 + 1e-9);
            Assert.Equal(0.9, pose.PerspectiveStrength, 9);
        });
        Assert.Contains(poses, pose => Math.Abs(pose.YawDegrees + 9) < 1e-9 && Math.Abs(pose.PitchDegrees + 6) < 1e-9);
        Assert.Contains(poses, pose => Math.Abs(pose.YawDegrees - 9) < 1e-9 && Math.Abs(pose.PitchDegrees - 6) < 1e-9);
    }

    [Fact]
    public void SmoothPose_HalvesTheGapAfterOneHalfLife()
    {
        var current = PerspectiveLayout.RestPose(0.6);
        var target = new PerspectivePose(15, -10, 0, 0.6);

        // Pick the time constant so the 60 ms frame cap is exactly one half-life:
        // exp(-ln 2) = 0.5, so every axis keeps exactly half of its remaining gap.
        var halfLife = PerspectiveLayout.MaxSmoothingStepSeconds;
        var step = PerspectiveLayout.SmoothPose(
            current,
            target,
            halfLife,
            timeConstantSeconds: halfLife / Math.Log(2));

        Assert.Equal(7.5, step.YawDegrees, 9);
        Assert.Equal(-5, step.PitchDegrees, 9);
        Assert.Equal(0, step.RollDegrees, 9);
        Assert.Equal(0.6, step.PerspectiveStrength, 9);
    }

    [Fact]
    public void SmoothPose_UsesThe140MillisecondTimeConstant()
    {
        var current = PerspectiveLayout.RestPose(0.8);
        var target = new PerspectivePose(15, -10, 0, 0.8);

        // 1 - exp(-0.06 / 0.14) = 0.3485609424689443 at the 60 ms step cap.
        var step = PerspectiveLayout.SmoothPose(current, target, 0.06);

        Assert.Equal(15 * 0.3485609424689443, step.YawDegrees, 9);
        Assert.Equal(-10 * 0.3485609424689443, step.PitchDegrees, 9);
        Assert.Equal(0.8, step.PerspectiveStrength, 9);
    }

    [Fact]
    public void SmoothPose_ClampsTheStepAndIgnoresInvalidDeltas()
    {
        var current = PerspectiveLayout.RestPose(0.8);
        var target = new PerspectivePose(15, -10, 0, 0.8);

        // Same cap as LineAnimationTimeline.MaxFrameStepSeconds: a stalled UI
        // thread must not jump (or overshoot) the pose in one frame.
        Assert.Equal(0.06, PerspectiveLayout.MaxSmoothingStepSeconds, 12);
        var capped = PerspectiveLayout.SmoothPose(current, target, PerspectiveLayout.MaxSmoothingStepSeconds);
        Assert.Equal(capped, PerspectiveLayout.SmoothPose(current, target, 10));
        Assert.Equal(capped, PerspectiveLayout.SmoothPose(current, target, 5));
        Assert.True(capped.YawDegrees > 0 && capped.YawDegrees < 15);

        // Zero, negative and NaN deltas make no progress at all.
        Assert.Equal(current, PerspectiveLayout.SmoothPose(current, target, 0));
        Assert.Equal(current, PerspectiveLayout.SmoothPose(current, target, -0.05));
        Assert.Equal(current, PerspectiveLayout.SmoothPose(current, target, double.NaN));
    }

    [Fact]
    public void SmoothPose_ApproachesFromEitherSideWithoutOvershoot()
    {
        var rest = PerspectiveLayout.RestPose(0.7);

        foreach (var target in new PerspectivePose[]
                 {
                     new(15, -10, 0, 0.7),
                     new(-15, 10, 0, 0.7),
                 })
        {
            var pose = rest;
            var previousYawGap = Math.Abs(target.YawDegrees - pose.YawDegrees);
            var previousPitchGap = Math.Abs(target.PitchDegrees - pose.PitchDegrees);
            for (var i = 0; i < 200; i++)
            {
                pose = PerspectiveLayout.SmoothPose(pose, target, 0.016);

                // Monotonic approach: never passes the target in either axis.
                var yawGap = Math.Abs(target.YawDegrees - pose.YawDegrees);
                var pitchGap = Math.Abs(target.PitchDegrees - pose.PitchDegrees);
                Assert.True(yawGap <= previousYawGap + 1e-12, "Yaw must never move away from the target.");
                Assert.True(pitchGap <= previousPitchGap + 1e-12, "Pitch must never move away from the target.");
                Assert.InRange(pose.YawDegrees, Math.Min(rest.YawDegrees, target.YawDegrees), Math.Max(rest.YawDegrees, target.YawDegrees));
                Assert.InRange(pose.PitchDegrees, Math.Min(rest.PitchDegrees, target.PitchDegrees), Math.Max(rest.PitchDegrees, target.PitchDegrees));
                previousYawGap = yawGap;
                previousPitchGap = pitchGap;
            }

            Assert.True(PerspectiveLayout.IsConverged(pose, target));
        }
    }

    [Fact]
    public void IsConverged_RequiresBothYawAndPitchWithinTheTolerance()
    {
        Assert.Equal(0.05, PerspectiveLayout.ConvergenceToleranceDegrees, 12);
        var target = new PerspectivePose(15, -10, 3, 0.6);

        Assert.True(PerspectiveLayout.IsConverged(target, target));
        Assert.True(PerspectiveLayout.IsConverged(target with { YawDegrees = 15 + 0.049, PitchDegrees = -10 - 0.049 }, target));
        Assert.False(PerspectiveLayout.IsConverged(target with { YawDegrees = 15 + 0.05 }, target));
        Assert.False(PerspectiveLayout.IsConverged(target with { PitchDegrees = -10 + 0.0501 }, target));
        Assert.False(PerspectiveLayout.IsConverged(target with { YawDegrees = 15.3 }, target));

        // Roll and strength are never driven by the mouse, so they never keep
        // the pose from converging.
        Assert.True(PerspectiveLayout.IsConverged(target with { RollDegrees = 9, PerspectiveStrength = 0.1 }, target));
    }

    [Fact]
    public void SmoothPose_FullAmplitudeIsVisuallySettledByHalfASecondAndConvergesUnderNinetyMilliseconds()
    {
        // Default sliders: yaw max 30, pitch max 20; the mouse adds at most 30%
        // of each limit, so the largest step is (9, -6) degrees.
        var rest = PerspectiveLayout.RestPose(0.9);
        var target = new PerspectivePose(9, -6, 0, 0.9);
        const double frame = 0.016;
        var pose = rest;
        var convergedAt = double.NaN;
        var yawAtHalfSecond = double.NaN;
        var pitchAtHalfSecond = double.NaN;

        for (var i = 1; i <= 200 && double.IsNaN(convergedAt); i++)
        {
            pose = PerspectiveLayout.SmoothPose(pose, target, frame);
            var elapsed = i * frame;

            // Never overshoot on the way down.
            Assert.InRange(pose.YawDegrees, 0, 9);
            Assert.InRange(pose.PitchDegrees, -6, 0);

            if (double.IsNaN(yawAtHalfSecond) && elapsed >= 0.5)
            {
                yawAtHalfSecond = 9 - pose.YawDegrees;
                pitchAtHalfSecond = -6 - pose.PitchDegrees;
            }

            if (PerspectiveLayout.IsConverged(pose, target))
            {
                convergedAt = elapsed;
            }
        }

        // tau = 140 ms: at 0.5 s the residual is exp(-0.5 / 0.14) = 2.8% of the
        // full amplitude, already imperceptible, well under 5%.
        Assert.True(yawAtHalfSecond < 9 * 0.05, $"Yaw residual at 0.5 s was {yawAtHalfSecond}.");
        Assert.True(pitchAtHalfSecond < 6 * 0.05, $"Pitch residual at 0.5 s was {pitchAtHalfSecond}.");

        // Reaching the 0.05 degree convergence threshold from full amplitude
        // takes tau * ln(9 / 0.05) = 0.727 s, i.e. 0.7-0.8 s, not 0.5 s.
        Assert.InRange(convergedAt, 0.6, 0.9);
    }

    private static bool Near(PerspectivePose pose, PerspectivePose expected) =>
        Math.Abs(pose.YawDegrees - expected.YawDegrees) < 1e-9
        && Math.Abs(pose.PitchDegrees - expected.PitchDegrees) < 1e-9
        && Math.Abs(pose.RollDegrees - expected.RollDegrees) < 1e-9
        && Math.Abs(pose.PerspectiveStrength - expected.PerspectiveStrength) < 1e-9;
}
