using FloatingLyrics.Core.Config;

namespace FloatingLyrics.App.Overlay;

public sealed record AnimationSettings(
    bool Elastic,
    bool Rotate,
    bool FlyIn,
    double Speed,
    double JitterPixels,
    double JitterDegrees,
    int FadeOutMs,
    bool Perspective3D,
    double PerspectiveYawMax,
    double PerspectivePitchMax,
    double PerspectiveRollMax,
    double PerspectiveStrength,
    double FloatAmplitude,
    double FloatSpeed,
    double ShakeAmplitude,
    MotionMode Mode,
    ExitEffect Exit,
    IReadOnlyList<GlitchBurstEffect> GlitchBurstEffects,
    IReadOnlyList<GlitchPersistentEffect> GlitchPersistentEffects,
    double GlitchIntensity,
    double GlitchIntervalSeconds,
    bool PerspectiveParallax = false,
    double PerspectiveParallaxAmount = 0.3);
