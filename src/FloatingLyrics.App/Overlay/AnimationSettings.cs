namespace FloatingLyrics.App.Overlay;

public sealed record AnimationSettings(
    bool Elastic,
    bool Rotate,
    bool FlyIn,
    double Speed,
    double JitterPixels,
    double JitterDegrees);
