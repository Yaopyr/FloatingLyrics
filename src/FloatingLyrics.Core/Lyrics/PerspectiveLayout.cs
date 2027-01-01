namespace FloatingLyrics.Core.Lyrics;

public readonly record struct PerspectivePose(
    double YawDegrees,
    double PitchDegrees,
    double RollDegrees,
    double PerspectiveStrength);

public static class PerspectiveLayout
{
    /// <summary>
    /// Distance outside the visible lyric rect, in DIP, over which the mouse
    /// influence fades from full to zero.
    /// </summary>
    public const double InfluenceRadiusDip = 160;

    /// <summary>
    /// Largest mouse increment per axis as a fraction of the configured slider
    /// maximum (the mouse may contribute at most 50% of the slider limit).
    /// </summary>
    public const double MouseDeltaRatio = 0.5;

    /// <summary>
    /// Hard ceiling of the total angle per axis, as a multiple of the slider
    /// maximum. Only reachable when a random base pose and the mouse increment
    /// stack (#31); with the zero base of mouse parallax alone the total is at
    /// most <see cref="MouseDeltaRatio"/> of the limit.
    /// </summary>
    public const double TotalLimitRatio = 1.5;

    /// <summary>
    /// Time constant (seconds) of the exponential follow the mouse parallax
    /// pose uses: each frame closes <c>1 - exp(-dt / tau)</c> of the remaining
    /// gap to the target. Because the factor is in [0, 1] the pose approaches
    /// the target monotonically, without overshoot or rebound.
    /// </summary>
    public const double SmoothingTimeConstantSeconds = 0.14;

    /// <summary>
    /// Largest per-step delta (seconds) the smoothing integrates. Matches the
    /// App timeline's <c>LineAnimationTimeline.MaxFrameStepSeconds = 0.06</c>:
    /// after a UI-thread stall a single step must not jump the pose.
    /// </summary>
    public const double MaxSmoothingStepSeconds = 0.06;

    /// <summary>
    /// Convergence threshold (degrees): the rendered pose counts as settled
    /// once both its yaw and pitch are strictly within this gap of the target.
    /// </summary>
    public const double ConvergenceToleranceDegrees = 0.05;

    // The projected bounds of a tilted rect are not convex in the angles, so
    // the envelope samples a dense grid of the reachable angle box instead of
    // trusting the four corners alone.
    private const int EnvelopeSamplesPerAxis = 17;

    /// <summary>
    /// One deterministic exponential-smoothing step from <paramref name="current"/>
    /// towards <paramref name="target"/>, closing
    /// <c>1 - exp(-dt / tau)</c> of every gap (all angles in degrees,
    /// <paramref name="deltaSeconds"/> in seconds). The step delta is clamped
    /// to [0, <see cref="MaxSmoothingStepSeconds"/>]; zero, negative or NaN
    /// deltas return <paramref name="current"/> unchanged. With a factor in
    /// [0, 1] the result never passes the target on any axis, so there is no
    /// overshoot or rebound.
    /// </summary>
    public static PerspectivePose SmoothPose(
        PerspectivePose current,
        PerspectivePose target,
        double deltaSeconds,
        double timeConstantSeconds = SmoothingTimeConstantSeconds)
    {
        if (!(deltaSeconds > 0))
        {
            return current;
        }

        var dt = Math.Min(deltaSeconds, MaxSmoothingStepSeconds);
        var tau = timeConstantSeconds > 0 ? timeConstantSeconds : SmoothingTimeConstantSeconds;
        var factor = 1 - Math.Exp(-dt / tau);
        return new PerspectivePose(
            current.YawDegrees + (target.YawDegrees - current.YawDegrees) * factor,
            current.PitchDegrees + (target.PitchDegrees - current.PitchDegrees) * factor,
            current.RollDegrees + (target.RollDegrees - current.RollDegrees) * factor,
            current.PerspectiveStrength + (target.PerspectiveStrength - current.PerspectiveStrength) * factor);
    }

    /// <summary>
    /// True once <paramref name="current"/> has settled onto <paramref name="target"/>:
    /// both the yaw and the pitch gap are strictly smaller than
    /// <paramref name="toleranceDegrees"/>. Roll and perspective strength are
    /// not driven by the mouse and never keep a pose from converging.
    /// </summary>
    public static bool IsConverged(
        PerspectivePose current,
        PerspectivePose target,
        double toleranceDegrees = ConvergenceToleranceDegrees) =>
        Math.Abs(current.YawDegrees - target.YawDegrees) < toleranceDegrees
        && Math.Abs(current.PitchDegrees - target.PitchDegrees) < toleranceDegrees;

    public static PerspectivePose Resolve(
        double yawMax,
        double pitchMax,
        double rollMax,
        double strength,
        double intensity,
        double directionRandom,
        double rollRandom)
    {
        var t = Math.Clamp(intensity, 0, 1);
        var sign = directionRandom >= 0 ? 1 : -1;

        return new PerspectivePose(
            Math.Max(0, yawMax) * t * sign,
            -Math.Max(0, pitchMax) * t,
            Math.Max(0, rollMax) * t * Math.Clamp(rollRandom, -1, 1),
            Math.Clamp(strength, 0, 1) * t);
    }

    public static double PerspectiveDistanceFactor(double strength) =>
        3.0 - 2.0 * Math.Clamp(strength, 0, 1);

    /// <summary>
    /// Flat base pose that keeps the configured perspective strength, so the
    /// eye distance (and therefore the parallax foreshortening) matches the
    /// random 3D pipeline even when the random perspective switch is off.
    /// </summary>
    public static PerspectivePose RestPose(double strength) =>
        new(0, 0, 0, Math.Clamp(strength, 0, 1));

    /// <summary>
    /// Normalises the cursor position against the visible lyric rect: the
    /// rect's centre maps to (0, 0), its right/bottom edges to +1 and its
    /// left/top edges to -1 (screen direction: horizontal grows right,
    /// vertical grows down). Positions outside the rect saturate at the edge.
    /// </summary>
    public static (double Horizontal, double Vertical) NormalizeCursor(
        double cursorX,
        double cursorY,
        double left,
        double top,
        double width,
        double height)
    {
        if (!(width > 0) || !(height > 0))
        {
            return (0, 0);
        }

        var horizontal = Math.Clamp((cursorX - (left + width / 2)) / (width / 2), -1, 1);
        var vertical = Math.Clamp((cursorY - (top + height / 2)) / (height / 2), -1, 1);
        return (horizontal, vertical);
    }

    /// <summary>
    /// Mouse influence of one line: 1 while the cursor is inside the visible
    /// rect, then a smoothstep falloff over <paramref name="radius"/> DIP
    /// measured from the nearest rect edge or corner, and 0 from the radius
    /// outwards.
    /// </summary>
    public static double Proximity(
        double cursorX,
        double cursorY,
        double left,
        double top,
        double width,
        double height,
        double radius = InfluenceRadiusDip)
    {
        var right = left + Math.Max(0, width);
        var bottom = top + Math.Max(0, height);
        var outsideX = Math.Max(0, Math.Max(left - cursorX, cursorX - right));
        var outsideY = Math.Max(0, Math.Max(top - cursorY, cursorY - bottom));
        var distance = Math.Sqrt(outsideX * outsideX + outsideY * outsideY);
        if (distance <= 0)
        {
            return 1;
        }

        if (!(radius > 0) || distance >= radius)
        {
            return 0;
        }

        var t = distance / radius;
        var smoothstep = t * t * (3 - 2 * t);
        return 1 - smoothstep;
    }

    /// <summary>
    /// Adds the mouse increment to a base pose. The horizontal cursor position
    /// drives yaw and the vertical position drives pitch, each up to
    /// <see cref="MouseDeltaRatio"/> of its slider maximum at full proximity.
    /// The sign makes the line "face the cursor": the edge on the cursor side
    /// recedes into the screen (for the WPF row-vector rotation used by the
    /// projection, a positive yaw recedes the right edge and a positive pitch
    /// recedes the top edge). Roll and perspective strength are never touched
    /// by the mouse, and the total angle is clamped to
    /// <see cref="TotalLimitRatio"/> times the slider maximum.
    /// </summary>
    public static PerspectivePose Compose(
        PerspectivePose basePose,
        double yawMax,
        double pitchMax,
        double normalizedHorizontal,
        double normalizedVertical,
        double proximity)
    {
        var horizontal = Math.Clamp(normalizedHorizontal, -1, 1);
        var vertical = Math.Clamp(normalizedVertical, -1, 1);
        var influence = Math.Clamp(proximity, 0, 1);
        var yawLimit = Math.Max(0, yawMax);
        var pitchLimit = Math.Max(0, pitchMax);

        var yaw = basePose.YawDegrees + horizontal * MouseDeltaRatio * yawLimit * influence;
        var pitch = basePose.PitchDegrees - vertical * MouseDeltaRatio * pitchLimit * influence;

        return basePose with
        {
            YawDegrees = Math.Clamp(yaw, -yawLimit * TotalLimitRatio, yawLimit * TotalLimitRatio),
            PitchDegrees = Math.Clamp(pitch, -pitchLimit * TotalLimitRatio, pitchLimit * TotalLimitRatio),
        };
    }

    /// <summary>
    /// Pose for a cursor at (<paramref name="cursorX"/>, <paramref name="cursorY"/>)
    /// relative to a visible rect, using the built-in influence radius.
    /// </summary>
    public static PerspectivePose ParallaxPose(
        PerspectivePose basePose,
        double yawMax,
        double pitchMax,
        double cursorX,
        double cursorY,
        double left,
        double top,
        double width,
        double height)
    {
        var (horizontal, vertical) = NormalizeCursor(cursorX, cursorY, left, top, width, height);
        var proximity = Proximity(cursorX, cursorY, left, top, width, height);
        return Compose(basePose, yawMax, pitchMax, horizontal, vertical, proximity);
    }

    /// <summary>
    /// Samples every pose the mouse can reach from <paramref name="basePose"/>:
    /// the angle box base ± <see cref="MouseDeltaRatio"/> of each limit,
    /// clamped to the <see cref="TotalLimitRatio"/> total ceiling, with the
    /// base roll and strength. Layout projects each sample to size the content
    /// window so no reachable pose is ever clipped.
    /// </summary>
    public static IReadOnlyList<PerspectivePose> EnvelopePoses(
        PerspectivePose basePose,
        double yawMax,
        double pitchMax)
    {
        var yawLimit = Math.Max(0, yawMax);
        var pitchLimit = Math.Max(0, pitchMax);
        var yawCeiling = yawLimit * TotalLimitRatio;
        var pitchCeiling = pitchLimit * TotalLimitRatio;
        var baseYaw = Math.Clamp(basePose.YawDegrees, -yawCeiling, yawCeiling);
        var basePitch = Math.Clamp(basePose.PitchDegrees, -pitchCeiling, pitchCeiling);
        var yawSpan = yawLimit * MouseDeltaRatio;
        var pitchSpan = pitchLimit * MouseDeltaRatio;
        var yawLow = Math.Clamp(baseYaw - yawSpan, -yawCeiling, yawCeiling);
        var yawHigh = Math.Clamp(baseYaw + yawSpan, -yawCeiling, yawCeiling);
        var pitchLow = Math.Clamp(basePitch - pitchSpan, -pitchCeiling, pitchCeiling);
        var pitchHigh = Math.Clamp(basePitch + pitchSpan, -pitchCeiling, pitchCeiling);

        var poses = new List<PerspectivePose>(EnvelopeSamplesPerAxis * EnvelopeSamplesPerAxis + 1)
        {
            basePose with
            {
                YawDegrees = baseYaw,
                PitchDegrees = basePitch,
            },
        };

        var steps = EnvelopeSamplesPerAxis - 1;
        for (var i = 0; i < EnvelopeSamplesPerAxis; i++)
        {
            var yaw = yawLow + (yawHigh - yawLow) * i / steps;
            for (var j = 0; j < EnvelopeSamplesPerAxis; j++)
            {
                var pitch = pitchLow + (pitchHigh - pitchLow) * j / steps;
                poses.Add(new PerspectivePose(yaw, pitch, basePose.RollDegrees, basePose.PerspectiveStrength));
            }
        }

        return poses;
    }
}
