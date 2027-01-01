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

    [Theory]
    [InlineData(30, 20)]
    [InlineData(60, 40)]
    public void Compose_WithRandomBaseAtTheSliderLimit_RespondsInAllFourDirections(
        double yawMax,
        double pitchMax)
    {
        // A random base pose can land right on the slider limit (yaw on either
        // sign, pitch always negative). The 1.5x total ceiling exists so the
        // mouse still moves the pose both ways on both axes from there.
        var basePose = new PerspectivePose(yawMax, -pitchMax, 7, 0.45);

        var right = PerspectiveLayout.Compose(basePose, yawMax, pitchMax, 1, 0, 1);
        var left = PerspectiveLayout.Compose(basePose, yawMax, pitchMax, -1, 0, 1);
        var below = PerspectiveLayout.Compose(basePose, yawMax, pitchMax, 0, 1, 1);
        var above = PerspectiveLayout.Compose(basePose, yawMax, pitchMax, 0, -1, 1);

        // Positive cursor side pushes yaw from the limit up to 1.5x; the other
        // side pulls it back down to 0.5x.
        Assert.Equal(yawMax * 1.5, right.YawDegrees, 9);
        Assert.Equal(yawMax * 0.5, left.YawDegrees, 9);
        Assert.True(right.YawDegrees > basePose.YawDegrees);
        Assert.True(left.YawDegrees < basePose.YawDegrees);
        Assert.Equal(basePose.PitchDegrees, right.PitchDegrees, 9);
        Assert.Equal(basePose.PitchDegrees, left.PitchDegrees, 9);

        // Pitch is always negative in the random pose: above lifts it to half
        // the limit, below pushes it to the -1.5x ceiling.
        Assert.Equal(-pitchMax * 0.5, above.PitchDegrees, 9);
        Assert.Equal(-pitchMax * 1.5, below.PitchDegrees, 9);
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

        Assert.Equal(1.4 * yawMax, PerspectiveLayout.Compose(basePose, yawMax, pitchMax, 1, 0, 1).YawDegrees, 9);
        Assert.Equal(0.4 * yawMax, PerspectiveLayout.Compose(basePose, yawMax, pitchMax, -1, 0, 1).YawDegrees, 9);
        Assert.Equal(-0.4 * pitchMax, PerspectiveLayout.Compose(basePose, yawMax, pitchMax, 0, -1, 1).PitchDegrees, 9);
        Assert.Equal(-1.4 * pitchMax, PerspectiveLayout.Compose(basePose, yawMax, pitchMax, 0, 1, 1).PitchDegrees, 9);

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
    public void ParallaxPose_WithARandomBase_AddsOnTopAndReturnsToTheRandomBaseWhenFar()
    {
        var basePose = new PerspectivePose(12, -7, 5, 0.42);

        // Rect (100, 50, 200, 60): right edge -> +0.5 * yaw limit on top of 12.
        var near = PerspectiveLayout.ParallaxPose(basePose, 30, 20, 300, 80, 100, 50, 200, 60);
        Assert.Equal(12 + 15, near.YawDegrees, 9);
        Assert.Equal(-7, near.PitchDegrees, 9);
        Assert.Equal(5, near.RollDegrees, 9);
        Assert.Equal(0.42, near.PerspectiveStrength, 9);

        // Outside the 160 DIP influence radius the pose is the random base
        // again, not the flat zero pose.
        var far = PerspectiveLayout.ParallaxPose(basePose, 30, 20, 300 + 161, 80, 100, 50, 200, 60);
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
        // strength and the mouse adds at most half the slider limit per axis.
        var parallaxOnlyBase = PerspectiveLayout.RestPose(strength);
        Assert.Equal(new PerspectivePose(0, 0, 0, strength), parallaxOnlyBase);
        var parallaxOnly = PerspectiveLayout.Compose(
            parallaxOnlyBase, yawMax, pitchMax, horizontal, vertical, proximity);
        Assert.Equal(horizontal * 0.5 * yawMax * proximity, parallaxOnly.YawDegrees, 9);
        Assert.Equal(-vertical * 0.5 * pitchMax * proximity, parallaxOnly.PitchDegrees, 9);
        Assert.Equal(0, parallaxOnly.RollDegrees, 9);
        Assert.Equal(strength, parallaxOnly.PerspectiveStrength, 9);

        // Both switches on: the same random base plus the same mouse increment,
        // with roll and strength untouched by the mouse.
        var both = PerspectiveLayout.Compose(
            randomBase, yawMax, pitchMax, horizontal, vertical, proximity);
        Assert.Equal(randomBase.YawDegrees + horizontal * 0.5 * yawMax * proximity, both.YawDegrees, 9);
        Assert.Equal(randomBase.PitchDegrees - vertical * 0.5 * pitchMax * proximity, both.PitchDegrees, 9);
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
            Assert.Equal(90 * direction, extreme.YawDegrees, 9);
            Assert.Equal(-60, extreme.PitchDegrees, 9);
            Assert.Equal(20, extreme.RollDegrees, 9);
            Assert.Equal(1, extreme.PerspectiveStrength, 9);

            var poses = PerspectiveLayout.EnvelopePoses(basePose, 60, 40, 600, 1200, 400);
            Assert.Contains(poses, pose => Near(pose, extreme));
            Assert.Contains(poses, pose => Near(pose, basePose));
            Assert.All(poses, pose =>
            {
                Assert.InRange(pose.YawDegrees, -90 - 1e-9, 90 + 1e-9);
                Assert.InRange(pose.PitchDegrees, -60 - 1e-9, 60 + 1e-9);
                Assert.Equal(20, pose.RollDegrees, 9);
                Assert.Equal(1, pose.PerspectiveStrength, 9);
            });
        }
    }

    [Fact]
    public void EnvelopePoses_CoversTheReachableMatrixBoxAroundTheBase()
    {
        var basePose = new PerspectivePose(10, -6, 5, 0.5);

        // yawMax 40 -> +-20 span, total limit +-60; pitchMax 20 -> +-10 span, limit +-30.
        var poses = PerspectiveLayout.EnvelopePoses(basePose, 40, 20, 400, 800, 300);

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
        var poses = PerspectiveLayout.EnvelopePoses(basePose, 40, 20, 400, 800, 300);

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
    public void EnvelopePoses_IncludesTheEyeClearanceSwitchCurve()
    {
        // Flat base at max strength: the strength distance is perspectiveWidth
        // (50), and the eye-clearance floor takes over once the 1.15x half
        // depth reaches it. With a 400 half-height that switch sits at
        // pitch = asin(50 / (1.15 * 400)), well inside the +/-10 degree box.
        var basePose = PerspectiveLayout.RestPose(1);
        var poses = PerspectiveLayout.EnvelopePoses(basePose, 30, 20, 50, 400, 800);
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
        // Base yaw 5 with a 30 degree slider gives the box [-10, 20]; the 33
        // grid samples do not land on zero, yet the zero rows are where the
        // eye-clearance floor turns and a peak can sit.
        var basePose = new PerspectivePose(5, 0, 0, 0.6);
        var poses = PerspectiveLayout.EnvelopePoses(basePose, 30, 20, 300, 600, 400);

        Assert.Contains(poses, pose => Math.Abs(pose.YawDegrees) < 1e-9);
        Assert.Contains(poses, pose => Math.Abs(pose.PitchDegrees) < 1e-9);
        Assert.All(poses, pose => Assert.InRange(pose.YawDegrees, -10 - 1e-9, 20 + 1e-9));
        Assert.All(poses, pose => Assert.InRange(pose.PitchDegrees, -10 - 1e-9, 10 + 1e-9));
    }

    [Fact]
    public void EnvelopeAngularStepDegrees_ReportsTheLargestGridStep()
    {
        // Flat base, max 60/40 sliders: box [-30, 30] x [-20, 20]; 33 samples
        // per axis means 32 steps, so the largest step is 60 / 32 degrees.
        var step = PerspectiveLayout.EnvelopeAngularStepDegrees(PerspectiveLayout.RestPose(1), 60, 40);
        Assert.Equal(60.0 / 32, step, 9);
    }

    [Fact]
    public void EnvelopePoses_WithZeroBase_StaysWithinHalfTheSliderLimit()
    {
        var poses = PerspectiveLayout.EnvelopePoses(PerspectiveLayout.RestPose(0.9), 30, 20, 300, 600, 300);

        Assert.All(poses, pose =>
        {
            Assert.InRange(pose.YawDegrees, -15 - 1e-9, 15 + 1e-9);
            Assert.InRange(pose.PitchDegrees, -10 - 1e-9, 10 + 1e-9);
            Assert.Equal(0.9, pose.PerspectiveStrength, 9);
        });
        Assert.Contains(poses, pose => Math.Abs(pose.YawDegrees + 15) < 1e-9 && Math.Abs(pose.PitchDegrees + 10) < 1e-9);
        Assert.Contains(poses, pose => Math.Abs(pose.YawDegrees - 15) < 1e-9 && Math.Abs(pose.PitchDegrees - 10) < 1e-9);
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
        // Default sliders: yaw max 30, pitch max 20; the mouse adds at most 50%
        // of each limit, so the largest step is (15, -10) degrees.
        var rest = PerspectiveLayout.RestPose(0.9);
        var target = new PerspectivePose(15, -10, 0, 0.9);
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
            Assert.InRange(pose.YawDegrees, 0, 15);
            Assert.InRange(pose.PitchDegrees, -10, 0);

            if (double.IsNaN(yawAtHalfSecond) && elapsed >= 0.5)
            {
                yawAtHalfSecond = 15 - pose.YawDegrees;
                pitchAtHalfSecond = -10 - pose.PitchDegrees;
            }

            if (PerspectiveLayout.IsConverged(pose, target))
            {
                convergedAt = elapsed;
            }
        }

        // tau = 140 ms: at 0.5 s the residual is exp(-0.5 / 0.14) = 2.8% of the
        // full amplitude, already imperceptible, well under 5%.
        Assert.True(yawAtHalfSecond < 15 * 0.05, $"Yaw residual at 0.5 s was {yawAtHalfSecond}.");
        Assert.True(pitchAtHalfSecond < 10 * 0.05, $"Pitch residual at 0.5 s was {pitchAtHalfSecond}.");

        // Reaching the 0.05 degree convergence threshold from full amplitude
        // takes tau * ln(15 / 0.05) = 0.799 s, i.e. 0.8-0.9 s, not 0.5 s.
        Assert.InRange(convergedAt, 0.6, 0.9);
    }

    private static bool Near(PerspectivePose pose, PerspectivePose expected) =>
        Math.Abs(pose.YawDegrees - expected.YawDegrees) < 1e-9
        && Math.Abs(pose.PitchDegrees - expected.PitchDegrees) < 1e-9
        && Math.Abs(pose.RollDegrees - expected.RollDegrees) < 1e-9
        && Math.Abs(pose.PerspectiveStrength - expected.PerspectiveStrength) < 1e-9;
}
