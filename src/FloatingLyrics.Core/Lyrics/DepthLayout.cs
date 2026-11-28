namespace FloatingLyrics.Core.Lyrics;

public readonly record struct DepthPose(
    double YawDegrees, double PitchDegrees, double PerspectiveDistance,
    double WidthInflation, double HeightInflation);

public readonly record struct DepthUnit(double Scale, double Opacity, double VerticalOffset);

public static class DepthLayout
{
    public static DepthPose LinePose(double strength, double yawRandom, double pitchRandom)
    {
        var s = Clamp(strength, 0, 1);
        var yaw = Clamp(yawRandom, -1, 1);
        var pitch = Clamp(pitchRandom, -1, 1);

        return new DepthPose(
            yaw * 7 * s,
            pitch * 5 * s,
            4000 - 3100 * s,
            1 + 0.18 * s,
            1 + 0.12 * s);
    }

    public static DepthUnit UnitDepth(double strength, double depthRandom)
    {
        var s = Clamp(strength, 0, 1);
        var depth = Clamp(depthRandom, -1, 1) * s;

        return new DepthUnit(
            1 + 0.06 * depth,
            1 - 0.12 * Math.Abs(depth),
            1.5 * depth);
    }

    private static double Clamp(double value, double min, double max) =>
        value < min ? min : value > max ? max : value;
}
