namespace FloatingLyrics.Core.Materials;

/// <summary>
/// How a glyph's fill is rendered after the material policy runs (ADR-0014).
/// </summary>
public enum GlyphRenderMode
{
    /// <summary>
    /// Plain standard glyph. Chosen when the material is Standard or the
    /// material strength is 0.
    /// </summary>
    Standard,

    /// <summary>
    /// Real host-backdrop glass: the blurred desktop is sampled behind the
    /// glyph fill through the compositor and Win2D effect graph.
    /// </summary>
    Glass,

    /// <summary>
    /// Clean baked translucent fallback used whenever real glass is not
    /// available: soft tinted/matte fill, directional top/left micro-highlight
    /// and light RGB-only grain, with no alpha noise and no dirty rim.
    /// </summary>
    MaterialFallback,
}
