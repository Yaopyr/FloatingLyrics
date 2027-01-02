using System.Numerics;
using FloatingLyrics.Core.Materials;
using Microsoft.Graphics.Canvas.Effects;
using Windows.Graphics.Effects;
using Windows.UI.Composition;

namespace FloatingLyrics.App.Overlay.Rendering;

/// <summary>
/// The numeric half of the glass fill effect graph, derived from a
/// <see cref="GlyphMaterialRecipe"/> through
/// <see cref="GlassEffectParameters.FromRecipe"/> (ADR-0014, ticket #46).
/// Kept free of Win2D types so the mapping is unit-testable without a graphics
/// device.
/// <para>
/// Optical split between the fill graph and the shell overlay: the fill graph
/// is neutral and per line (live host backdrop → extra Gaussian blur →
/// luminosity lift + matte transfer), while every per-glyph colour layer
/// (glyph/cover tint, haze, directional clear-coat highlight, edge refraction,
/// chromatic dispersion, grain) lives in the baked shell overlay that the
/// software compositor draws above the fill. The graph therefore never tints
/// and the tint is never applied twice. The matte transfer is what makes
/// frosted distinct from acrylic: desaturation plus contrast compression pull
/// the blurred backdrop toward a milky, low-contrast surface, while acrylic
/// (matte ≈ 0) keeps it vivid.
/// </para>
/// </summary>
/// <param name="BlurAmount">
/// Extra Gaussian blur applied to the live host backdrop, in DIPs, on top of
/// the DWM blur the host backdrop brush already carries.
/// </param>
/// <param name="LuminosityLift">
/// Additive white lift (0–1) applied to the opaque blurred backdrop inside the
/// fill. The fill carries the neutral share of the recipe luminosity; the
/// per-glyph haze mix on top of the tinted film lives in the shell overlay.
/// </param>
/// <param name="Contrast">
/// Contrast factor (0–1) of the matte transfer applied to the blurred backdrop
/// (1 = untouched, smaller = compressed toward mid grey).
/// </param>
/// <param name="Saturation">
/// Saturation factor (0–1) of the matte transfer (1 = vivid, 0 = greyscale).
/// </param>
public readonly record struct GlassFillEffectPlan(
    float BlurAmount,
    float LuminosityLift,
    float Contrast,
    float Saturation)
{
    /// <summary>Share of the recipe luminosity opacity contributed by the neutral glass fill.</summary>
    public const double LuminosityLiftScale = 0.30;

    /// <summary>Upper bound of the extra blur in DIPs; keeps the effect graph bounded.</summary>
    public const double MaxBlurAmount = 24.0;

    /// <summary>Contrast reduction at <c>Matte = 1</c> (frosted compresses to this factor).</summary>
    public const double MatteContrastReduction = 0.55;

    /// <summary>Desaturation at <c>Matte = 1</c> (frosted drops this share of colour).</summary>
    public const double MatteDesaturation = 0.65;

    // Rec.709 luma weights used by the desaturation matrix and the stage preview.
    public const float LumaR = 0.2126f;
    public const float LumaG = 0.7152f;
    public const float LumaB = 0.0722f;

    /// <summary>Maps the recipe parameters onto the fill effect graph values.</summary>
    public static GlassFillEffectPlan FromParameters(GlassEffectParameters parameters)
    {
        var matte = Math.Clamp(parameters.Matte, 0, 1);
        return new GlassFillEffectPlan(
            BlurAmount: (float)Math.Clamp(parameters.BlurAmount, 0, MaxBlurAmount),
            LuminosityLift: (float)Math.Clamp(parameters.LuminosityOpacity * LuminosityLiftScale, 0, 1),
            Contrast: (float)(1 - MatteContrastReduction * matte),
            Saturation: (float)(1 - MatteDesaturation * matte));
    }

    /// <summary>Convenience mapping from the immutable recipe.</summary>
    public static GlassFillEffectPlan FromRecipe(GlyphMaterialRecipe recipe) =>
        FromParameters(GlassEffectParameters.FromRecipe(recipe));

    /// <summary>
    /// The plain affine colour transfer of the fill graph: desaturate (matte),
    /// compress contrast toward mid grey (matte), then lift toward white
    /// (luminosity). For an opaque premultiplied input (<c>A = 1</c>) this is
    /// a pure map of the colour channels; alpha is left untouched.
    /// <code>
    /// out_c = (1 − L) · (k · (S · in)_c + 0.5 · (1 − k)) + L
    /// </code>
    /// with <c>L</c> the luminosity lift, <c>k</c> the contrast factor and
    /// <c>S</c> the saturation matrix. With <c>L = 0, k = 1, s = 1</c> every
    /// coefficient is the identity and the offset is zero. Kept free of Win2D
    /// types so the transfer is unit-testable; <see cref="BuildColorMatrix"/>
    /// copies it into the Win2D matrix.
    /// </summary>
    public GlassFillTransfer CreateTransfer()
    {
        var lift = Math.Clamp(LuminosityLift, 0f, 1f);
        var contrast = Math.Clamp(Contrast, 0f, 1f);
        var saturation = Math.Clamp(Saturation, 0f, 1f);
        var scale = (1f - lift) * contrast;
        var offset = (1f - lift) * 0.5f * (1f - contrast) + lift;
        var grey = 1f - saturation;

        return new GlassFillTransfer(
            M11: scale * (saturation + grey * LumaR),
            M21: scale * (grey * LumaG),
            M31: scale * (grey * LumaB),
            M12: scale * (grey * LumaR),
            M22: scale * (saturation + grey * LumaG),
            M32: scale * (grey * LumaB),
            M13: scale * (grey * LumaR),
            M23: scale * (grey * LumaG),
            M33: scale * (saturation + grey * LumaB),
            Offset: offset);
    }

    /// <summary>
    /// Builds the Win2D colour matrix of the fill graph from
    /// <see cref="CreateTransfer"/>: the colour rows carry the matte transfer
    /// and the neutral lift; alpha passes through unchanged (opaque host
    /// backdrop, fourth column zero).
    /// </summary>
    public Matrix5x4 BuildColorMatrix()
    {
        var t = CreateTransfer();
        return new Matrix5x4
        {
            M11 = t.M11,
            M12 = t.M12,
            M13 = t.M13,
            M21 = t.M21,
            M22 = t.M22,
            M23 = t.M23,
            M31 = t.M31,
            M32 = t.M32,
            M33 = t.M33,
            M44 = 1f,
            M51 = t.Offset,
            M52 = t.Offset,
            M53 = t.Offset,
        };
    }
}

/// <summary>
/// The plain affine 3-channel transfer behind the neutral Win2D fill matrix
/// (see <see cref="GlassFillEffectPlan.CreateTransfer"/>). Row = input
/// channel, column = output channel, matching the Win2D
/// <c>Matrix5x4</c> convention (<c>out_c = Σ in_i · M_i,c + Offset</c>).
/// </summary>
public readonly record struct GlassFillTransfer(
    float M11,
    float M21,
    float M31,
    float M12,
    float M22,
    float M32,
    float M13,
    float M23,
    float M33,
    float Offset)
{
    /// <summary>Applies the transfer to one straight colour.</summary>
    public (float R, float G, float B) Apply(float r, float g, float b) => (
        r * M11 + g * M21 + b * M31 + Offset,
        r * M12 + g * M22 + b * M32 + Offset,
        r * M13 + g * M23 + b * M33 + Offset);
}

/// <summary>
/// Builds the Win2D effect graph wrapped around the host backdrop brush:
/// <c>HostBackdropBrush → GaussianBlur(extra blur) → ColorMatrix(lift + matte)</c>.
/// The graph is only the neutral fill inside the glyph mask; the per-glyph
/// tint, haze, clear-coat highlight, edge refraction, chromatic dispersion,
/// grain, outer stroke and glow come from the software shell overlay layer.
/// A raw <c>HostBackdropBrush</c> cannot be a <c>MaskBrush.Source</c>, so the
/// effect wrapper is required even when the blur amount is zero.
/// </summary>
internal static class GlassFillEffectFactory
{
    public static IGraphicsEffect Create(GlassFillEffectPlan plan)
    {
        // The extra Gaussian blur sits on top of the DWM blur the host backdrop
        // already carries: a small supplement for acrylic, a heavy one for frosted.
        IGraphicsEffect effect = new GaussianBlurEffect
        {
            BlurAmount = plan.BlurAmount,
            Source = new CompositionEffectSourceParameter(SourceParameterName),
        };

        // Neutral luminosity lift and the frosted matte transfer in one matrix.
        // The host backdrop output is opaque, so the additive offsets keep the
        // image valid premultiplied colour: A = 1 and the 4th column stays 0.
        effect = new ColorMatrixEffect
        {
            ColorMatrix = plan.BuildColorMatrix(),
            Source = effect,
        };

        return effect;
    }

    /// <summary>Name of the effect source bound to the host backdrop brush.</summary>
    public const string SourceParameterName = "src";
}
