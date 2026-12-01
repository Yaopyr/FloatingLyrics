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
/// The timeline owns one instance and rewrites its fields on every sample, so
/// the caller must not keep it across samples; copy the values that outlive the
/// frame. <see cref="Glyphs"/> is a fixed-length array reused the same way.
/// <see cref="Opacity"/> is the exit factor only (1 while idle, fading to 0
/// during an exit); the surface multiplies it by the style opacity so the
/// configured base transparency is not lost.
/// <see cref="TranslationOpacity"/> is the separate translation fade.
/// </summary>
public sealed class LineSample
{
    public LineSample(GlyphFrame[] glyphs)
    {
        ArgumentNullException.ThrowIfNull(glyphs);
        Glyphs = glyphs;
    }

    public GlyphFrame[] Glyphs { get; }

    public double LineOffsetX { get; set; }

    public double LineOffsetY { get; set; }

    public double LineRotation { get; set; }

    public double LineScale { get; set; } = 1;

    public double Opacity { get; set; } = 1;

    public double TranslationOpacity { get; set; }
}
