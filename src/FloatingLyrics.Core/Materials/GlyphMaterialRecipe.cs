namespace FloatingLyrics.Core.Materials;

/// <summary>
/// Immutable material recipe: the numeric look of one glyph material at one
/// strength (ADR-0014). Every dimension is 0 for Standard and grows
/// monotonically with strength from 0 to 1. There is deliberately no
/// readability floor: <see cref="Translucency"/> may leave the fill highly
/// transparent at 100% strength.
/// </summary>
/// <param name="BlurAmount">
/// Extra Gaussian blur applied on top of the host backdrop blur, in DIPs for
/// the Win2D effect graph (acrylic adds a small clear-glass supplement, frosted
/// a heavy one).
/// </param>
/// <param name="TintOpacity">Opacity of the glass tint layer (0–1).</param>
/// <param name="LuminosityOpacity">
/// Strength of the luminosity/haze layer that lifts the surface toward a
/// consistent luminance (0–1).
/// </param>
/// <param name="SpecularHighlight">Strength of the directional clear-coat sheen (0–1).</param>
/// <param name="EdgeRefraction">Strength of the subtle inner edge refraction (0–1).</param>
/// <param name="Dispersion">Strength of the very light chromatic dispersion at the edge (0–1).</param>
/// <param name="NoiseOpacity">Opacity of the fine low-amplitude grain overlay (0–1).</param>
/// <param name="Translucency">
/// Overall transparency of the fill (0–1): 0 is opaque, values near 1 let
/// almost all background through.
/// </param>
/// <param name="Matte">
/// How strongly the blurred backdrop is flattened into a matte frosted surface
/// (0–1): drives desaturation and contrast compression of the glass fill.
/// Acrylic keeps the backdrop vivid; frosted turns it milky and low-contrast.
/// </param>
public sealed record GlyphMaterialRecipe(
    double BlurAmount,
    double TintOpacity,
    double LuminosityOpacity,
    double SpecularHighlight,
    double EdgeRefraction,
    double Dispersion,
    double NoiseOpacity,
    double Translucency,
    double Matte = 0)
{
    /// <summary>The all-zero recipe carried by the Standard render mode.</summary>
    public static GlyphMaterialRecipe None { get; } = new(0, 0, 0, 0, 0, 0, 0, 0, 0);
}
