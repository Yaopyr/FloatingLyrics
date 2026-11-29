using FloatingLyrics.Core.Config;

namespace FloatingLyrics.Core.Lyrics;

public readonly record struct PerspectivePose(
    double YawDegrees,
    double PitchDegrees,
    double RollDegrees,
    double PerspectiveStrength);

public static class PerspectiveLayout
{
    public static PerspectivePose Resolve(
        double yawMax,
        double pitchMax,
        double rollMax,
        double strength,
        PerspectiveDirection direction,
        double intensity,
        double directionRandom,
        double rollRandom)
    {
        var t = Math.Clamp(intensity, 0, 1);
        var sign = direction switch
        {
            PerspectiveDirection.LeftFarRightNear => -1,
            PerspectiveDirection.RightFarLeftNear => 1,
            _ => directionRandom >= 0 ? 1 : -1,
        };

        return new PerspectivePose(
            Math.Max(0, yawMax) * t * sign,
            -Math.Max(0, pitchMax) * t,
            Math.Max(0, rollMax) * t * Math.Clamp(rollRandom, -1, 1),
            Math.Clamp(strength, 0, 1) * t);
    }

    public static double PerspectiveDistanceFactor(double strength) =>
        3.0 - 2.0 * Math.Clamp(strength, 0, 1);
}
