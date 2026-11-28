using FloatingLyrics.Core.Config;

namespace FloatingLyrics.Core.Lyrics;

public readonly record struct DepthPose(
    double YawDegrees, double PitchDegrees, double WidthInflation, double HeightInflation);

public readonly record struct DepthUnit(double Scale, double Opacity, double VerticalOffset);

public static class DepthLayout
{
    public static int ResolveDirection(DepthDirection mode, double randomUnit) =>
        mode switch
        {
            DepthDirection.LeftFarRightNear => 1,
            DepthDirection.RightFarLeftNear => -1,
            _ => randomUnit >= 0 ? 1 : -1,
        };

    public static DepthPose LinePose(double strength, int direction, double yawJitter, double pitchRandom)
    {
        var s = Clamp(strength, 0, 1);
        var yaw = Clamp(yawJitter, -1, 1);
        var pitch = Clamp(pitchRandom, -1, 1);

        return new DepthPose(
            direction * 10 * s + yaw * 2 * s,
            pitch * 3 * s,
            1 + 0.18 * s,
            1 + 0.12 * s);
    }

    public static DepthUnit UnitDepth(double strength, double position, int direction)
    {
        var s = Clamp(strength, 0, 1);
        var depth = direction * (2 * Clamp(position, 0, 1) - 1);

        return new DepthUnit(
            1 + 0.15 * s * depth,
            1 - 0.25 * s * Math.Max(0, -depth),
            -2 * s * depth);
    }

    public static IReadOnlyList<double> ScaledWidths(
        IReadOnlyList<double> baseWidths, double strength, int direction)
    {
        if (baseWidths.Count == 0)
        {
            return [];
        }

        var total = 0d;
        foreach (var width in baseWidths)
        {
            total += width;
        }

        if (total <= 0)
        {
            return new double[baseWidths.Count];
        }

        var scaled = new double[baseWidths.Count];
        var cumulative = 0d;
        for (var i = 0; i < baseWidths.Count; i++)
        {
            var center = cumulative + baseWidths[i] / 2;
            var position = center / total;
            scaled[i] = baseWidths[i] * UnitDepth(strength, position, direction).Scale;
            cumulative += baseWidths[i];
        }

        return scaled;
    }

    private static double Clamp(double value, double min, double max) =>
        value < min ? min : value > max ? max : value;
}
