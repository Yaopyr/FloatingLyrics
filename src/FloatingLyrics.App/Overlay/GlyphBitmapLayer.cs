namespace FloatingLyrics.App.Overlay;

/// <summary>
/// Which layer of a glyph <see cref="GlyphBitmapCache"/> bakes. Every layer
/// uses the same padding, pixel size and DPI for the same text and style, so
/// the layers are registered pixel for pixel; the layer is part of the cache
/// key so entries can never collide.
/// </summary>
public enum GlyphBitmapLayer
{
    /// <summary>The complete standard or material-fallback glyph.</summary>
    Composite,

    /// <summary>
    /// Glass fill mask: white premultiplied fill coverage only (R = G = B = A),
    /// with no glyph colour, outline stroke, glow or material effect.
    /// </summary>
    FillMask,

    /// <summary>
    /// Glass overlay shell: the outer half of the outline stroke, the glow
    /// halo, a semi-transparent glass tint with a top/left clear-coat
    /// highlight and light grain. The interior never carries an opaque fill.
    /// </summary>
    Shell,
}
