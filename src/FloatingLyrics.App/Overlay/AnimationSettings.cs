using FloatingLyrics.Core.Config;

namespace FloatingLyrics.App.Overlay;

public sealed record AnimationSettings(
    bool Elastic,
    bool Rotate,
    bool FlyIn,
    double Speed,
    double JitterPixels,
    double JitterDegrees,
    double DepthStrength,
    double FloatAmplitude,
    double FloatSpeed,
    double ShakeAmplitude,
    DepthDirection Direction,
    MotionMode Mode,
    ExitEffect Exit);
