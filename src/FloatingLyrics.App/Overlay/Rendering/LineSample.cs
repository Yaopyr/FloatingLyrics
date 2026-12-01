namespace FloatingLyrics.App.Overlay.Rendering;

/// <summary>
/// Per-glyph state of one sampled frame. <see cref="OffsetX"/> / <see cref="OffsetY"/>
/// add the pop fly-in, the ambient shake and the exit scatter displacement;
/// <see cref="Scale"/> multiplies the pop scale with the exit scale, and
/// <see cref="Rotation"/> is the resting rotation plus both contributions.
/// <see cref="TransformOffset"/> selects the displacement order: when true the
/// offset is applied before the scale and rotation (the old scatter/reverse
/// per-glyph transform group, so the displacement shrinks and rotates with the
/// glyph); when false it is applied last (the pop fly-in, whose translation
/// sits outside the rotation).
/// </summary>
public readonly record struct GlyphFrame(
    double Scale,
    double Rotation,
    double OffsetX,
    double OffsetY,
    double Opacity,
    bool Visible,
    bool TransformOffset = false);

/// <summary>
/// One frame of a lyric line produced by <see cref="LineAnimationTimeline"/>.
/// <see cref="Opacity"/> is the exit factor only (1 while idle, fading to 0
/// during an exit); the surface multiplies it by the style opacity so the
/// configured base transparency is not lost.
/// <see cref="TranslationOpacity"/> is the separate translation fade.
/// </summary>
public sealed record LineSample(
    GlyphFrame[] Glyphs,
    double LineOffsetX,
    double LineOffsetY,
    double LineRotation,
    double LineScale,
    double Opacity,
    double TranslationOpacity);
