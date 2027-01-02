using FloatingLyrics.Core.Config;

namespace FloatingLyrics.Core.Materials;

/// <summary>
/// Pure numeric parameters for the Win2D effect graph and the stage preview,
/// derived from a <see cref="GlyphMaterialRecipe"/> (ADR-0014). The record
/// deliberately uses no Win2D or GPU types so the mapping can be unit-tested
/// without a device. In the real glass path the fill graph consumes the
/// Gaussian blur, the neutral luminosity lift and the matte transfer
/// (desaturation/contrast), while the per-glyph tint, haze, clear-coat
/// highlight, edge refraction, dispersion and grain are baked into the shell
/// overlay that sits above the fill (no tint is applied twice).
/// </summary>
/// <param name="BlurAmount">Gaussian blur supplement on top of the host backdrop, in DIPs.</param>
/// <param name="TintOpacity">Opacity of the tint colour layer (0–1).</param>
/// <param name="LuminosityOpacity">Opacity of the luminosity/haze layer (0–1).</param>
/// <param name="HighlightOpacity">Opacity of the directional clear-coat highlight overlay (0–1).</param>
/// <param name="RefractionStrength">Strength of the edge refraction effect (0–1).</param>
/// <param name="DispersionStrength">Strength of the light chromatic dispersion (0–1).</param>
/// <param name="NoiseOpacity">Opacity of the fine grain overlay (0–1).</param>
/// <param name="SurfaceOpacity">
/// Overall opacity of the glass fill layer: 1 keeps the fill in place, smaller
/// values let more of the blurred backdrop through (1 − recipe translucency).
/// </param>
/// <param name="Matte">
/// Strength of the matte transfer applied to the blurred backdrop (0–1):
/// desaturation plus contrast compression that flatten a frosted fill into a
/// milky low-contrast surface. Zero for clear acrylic.
/// </param>
public sealed record GlassEffectParameters(
    double BlurAmount,
    double TintOpacity,
    double LuminosityOpacity,
    double HighlightOpacity,
    double RefractionStrength,
    double DispersionStrength,
    double NoiseOpacity,
    double SurfaceOpacity,
    double Matte = 0)
{
    /// <summary>Maps an immutable recipe onto the effect graph parameters.</summary>
    public static GlassEffectParameters FromRecipe(GlyphMaterialRecipe recipe)
    {
        ArgumentNullException.ThrowIfNull(recipe);
        return new GlassEffectParameters(
            BlurAmount: recipe.BlurAmount,
            TintOpacity: recipe.TintOpacity,
            LuminosityOpacity: recipe.LuminosityOpacity,
            HighlightOpacity: recipe.SpecularHighlight,
            RefractionStrength: recipe.EdgeRefraction,
            DispersionStrength: recipe.Dispersion,
            NoiseOpacity: recipe.NoiseOpacity,
            SurfaceOpacity: Math.Clamp(1 - recipe.Translucency, 0, 1),
            Matte: Math.Clamp(recipe.Matte, 0, 1));
    }

    /// <summary>
    /// Convenience mapping straight from the configured material and strength;
    /// follows the same policy as <see cref="GlyphMaterialPolicy.Resolve"/>.
    /// </summary>
    public static GlassEffectParameters FromMaterial(GlyphMaterial material, double strength) =>
        FromRecipe(GlyphMaterialPolicy.BuildRecipe(material, strength));
}
