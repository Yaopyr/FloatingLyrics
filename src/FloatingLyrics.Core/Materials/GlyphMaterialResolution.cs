using FloatingLyrics.Core.Config;

namespace FloatingLyrics.Core.Materials;

/// <summary>
/// The material policy result for one glyph style: the resolved render mode,
/// the normalised material and strength, and the immutable recipe that mode
/// should use. Standard resolutions carry <see cref="GlyphMaterialRecipe.None"/>.
/// </summary>
public sealed record GlyphMaterialResolution(
    GlyphRenderMode RenderMode,
    GlyphMaterial Material,
    double Strength,
    GlyphMaterialRecipe Recipe)
{
    public bool IsStandard => RenderMode == GlyphRenderMode.Standard;

    public bool IsGlass => RenderMode == GlyphRenderMode.Glass;

    public bool IsFallback => RenderMode == GlyphRenderMode.MaterialFallback;
}
