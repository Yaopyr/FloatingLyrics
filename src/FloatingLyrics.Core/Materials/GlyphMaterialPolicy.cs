using FloatingLyrics.Core.Config;

namespace FloatingLyrics.Core.Materials;

/// <summary>
/// Pure glyph material policy (ADR-0014). It turns the configured material,
/// the material strength and the runtime capabilities into a render mode and
/// an immutable recipe, without touching WPF, Win2D or any Windows type:
/// <list type="bullet">
/// <item>Standard material, zero strength or an undefined material → Standard
/// with the zero recipe.</item>
/// <item>Active material with every real-glass capability → Glass.</item>
/// <item>Active material with any capability missing → MaterialFallback
/// (still carrying the material's recipe so the fallback look stays
/// distinct).</item>
/// </list>
/// Strength is clamped to 0–1; NaN falls back to the configured default. The
/// outputs are deterministic and culture-independent, and 100% has no
/// readability floor.
/// </summary>
public static class GlyphMaterialPolicy
{
    // Acrylic: the clearer slab of glass — the host backdrop already carries
    // the DWM blur, so acrylic only adds a small blur supplement, a light vivid
    // tint, a moderate neutral luminosity lift, a strong top/left clear-coat
    // sheen, visible inner edge refraction with a very light chromatic fringe,
    // the lighter grain and the more translucent fill. Almost no matte.
    private const double AcrylicBlurAmount = 3.0;
    private const double AcrylicTintOpacity = 0.44;
    private const double AcrylicLuminosityOpacity = 0.50;
    private const double AcrylicSpecularHighlight = 0.80;
    private const double AcrylicEdgeRefraction = 0.60;
    private const double AcrylicDispersion = 0.30;
    private const double AcrylicNoiseOpacity = 0.045;
    private const double AcrylicTranslucency = 0.72;
    private const double AcrylicMatte = 0.08;

    // Frosted: a noticeably heavier blur supplement, high-opacity matte tint
    // and haze for a milky low-contrast surface (Matte drives desaturation and
    // contrast compression of the fill), almost no specular sheen, minimal edge
    // refraction/dispersion and the denser fill.
    private const double FrostedBlurAmount = 18.0;
    private const double FrostedTintOpacity = 0.74;
    private const double FrostedLuminosityOpacity = 0.92;
    private const double FrostedSpecularHighlight = 0.04;
    private const double FrostedEdgeRefraction = 0.06;
    private const double FrostedDispersion = 0.02;
    private const double FrostedNoiseOpacity = 0.035;
    private const double FrostedTranslucency = 0.55;
    private const double FrostedMatte = 1.00;

    /// <summary>
    /// Normalises a raw strength: NaN falls back to
    /// <see cref="AppearanceConfig.DefaultMaterialStrength"/>; everything else
    /// is clamped to 0–1 (so ±Infinity clamp to 0 or 1).
    /// </summary>
    public static double NormalizeStrength(double strength)
    {
        if (double.IsNaN(strength))
        {
            return AppearanceConfig.DefaultMaterialStrength;
        }

        return Math.Clamp(strength, 0, 1);
    }

    /// <summary>
    /// Resolves the configured material and strength against the runtime
    /// capabilities. A null capability set means "glass unavailable".
    /// </summary>
    public static GlyphMaterialResolution Resolve(
        GlyphMaterial material,
        double strength,
        GlyphMaterialCapabilities? capabilities = null)
    {
        var normalizedMaterial = Enum.IsDefined(material) ? material : GlyphMaterial.Standard;
        var normalizedStrength = NormalizeStrength(strength);

        if (normalizedMaterial == GlyphMaterial.Standard || normalizedStrength <= 0)
        {
            return new GlyphMaterialResolution(
                GlyphRenderMode.Standard,
                normalizedMaterial,
                normalizedStrength,
                GlyphMaterialRecipe.None);
        }

        var glassAvailable = (capabilities ?? GlyphMaterialCapabilities.Unavailable).CanUseRealGlass;
        var mode = glassAvailable ? GlyphRenderMode.Glass : GlyphRenderMode.MaterialFallback;
        return new GlyphMaterialResolution(
            mode,
            normalizedMaterial,
            normalizedStrength,
            BuildRecipe(normalizedMaterial, normalizedStrength));
    }

    /// <summary>
    /// Builds the immutable recipe for a material at a strength. Standard or
    /// zero strength yields <see cref="GlyphMaterialRecipe.None"/>; every
    /// dimension of an active material scales linearly with the normalised
    /// strength, so it is monotonic and deterministic.
    /// </summary>
    public static GlyphMaterialRecipe BuildRecipe(GlyphMaterial material, double strength)
    {
        var normalizedMaterial = Enum.IsDefined(material) ? material : GlyphMaterial.Standard;
        var normalizedStrength = NormalizeStrength(strength);
        if (normalizedMaterial == GlyphMaterial.Standard || normalizedStrength <= 0)
        {
            return GlyphMaterialRecipe.None;
        }

        var frosted = normalizedMaterial == GlyphMaterial.Frosted;
        return new GlyphMaterialRecipe(
            BlurAmount: (frosted ? FrostedBlurAmount : AcrylicBlurAmount) * normalizedStrength,
            TintOpacity: (frosted ? FrostedTintOpacity : AcrylicTintOpacity) * normalizedStrength,
            LuminosityOpacity: (frosted ? FrostedLuminosityOpacity : AcrylicLuminosityOpacity) * normalizedStrength,
            SpecularHighlight: (frosted ? FrostedSpecularHighlight : AcrylicSpecularHighlight) * normalizedStrength,
            EdgeRefraction: (frosted ? FrostedEdgeRefraction : AcrylicEdgeRefraction) * normalizedStrength,
            Dispersion: (frosted ? FrostedDispersion : AcrylicDispersion) * normalizedStrength,
            NoiseOpacity: (frosted ? FrostedNoiseOpacity : AcrylicNoiseOpacity) * normalizedStrength,
            Translucency: (frosted ? FrostedTranslucency : AcrylicTranslucency) * normalizedStrength,
            Matte: (frosted ? FrostedMatte : AcrylicMatte) * normalizedStrength);
    }
}
