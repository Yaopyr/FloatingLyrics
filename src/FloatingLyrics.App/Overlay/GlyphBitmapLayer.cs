namespace FloatingLyrics.App.Overlay;

/// <summary>
/// Which layer of a glyph <see cref="GlyphBitmapCache"/> bakes.
/// <see cref="Composite"/> is the complete standard or material-fallback
/// glyph. <see cref="FillMask"/> and <see cref="Shell"/> are reserved for the
/// glass software layers of the real-glass route and are not baked yet, but
/// they are part of the cache key so glass layers can never collide with the
/// composite bake.
/// </summary>
public enum GlyphBitmapLayer
{
    Composite,
    FillMask,
    Shell,
}
