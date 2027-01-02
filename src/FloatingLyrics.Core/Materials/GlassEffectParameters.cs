namespace FloatingLyrics.Core.Materials;

/// <summary>
/// The single recipe → glass fill-effect mapping (ADR-0014). Pure numeric
/// parameters for the neutral per-line fill graph used by the Win2D effect
/// brush, the software dust snapshot and the settings stage preview; the
/// record uses no Win2D or GPU types so it stays unit-testable without a
/// device.
/// <para>
/// Only the dimensions the fill actually consumes are carried here: the extra
/// Gaussian blur, the neutral luminosity lift and the matte transfer
/// (desaturation plus contrast compression). The per-glyph colour layers
/// (glyph/cover tint, haze, directional clear-coat highlight, edge refraction,
/// chromatic dispersion and grain) read the recipe directly in the shell
/// overlay, so the tint is never applied twice. All values are bounded by
/// <see cref="FromRecipe"/>.
/// </para>
/// </summary>
/// <param name="BlurAmount">
/// Extra Gaussian blur applied on top of the host backdrop blur, in DIPs
/// (bounded by <see cref="MaxBlurAmount"/>).
/// </param>
/// <param name="LuminosityLift">
/// Additive white lift (0–1) applied to the opaque blurred backdrop inside the
/// fill: a fixed share of the recipe luminosity. The shell overlay carries the
/// rest of the haze.
/// </param>
/// <param name="Contrast">
/// Contrast factor (0–1) of the matte transfer (1 = untouched, smaller
/// compresses toward mid grey).
/// </param>
/// <param name="Saturation">
/// Saturation factor (0–1) of the matte transfer (1 = vivid, 0 = greyscale).
/// </param>
public readonly record struct GlassEffectParameters(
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

    /// <summary>
    /// Maps the immutable recipe onto the bounded fill-graph parameters. Every
    /// input is clamped, so a hand-built recipe with out-of-range values can
    /// never leave the graph bounds.
    /// </summary>
    public static GlassEffectParameters FromRecipe(GlyphMaterialRecipe recipe)
    {
        ArgumentNullException.ThrowIfNull(recipe);
        var matte = Math.Clamp(recipe.Matte, 0, 1);
        return new GlassEffectParameters(
            BlurAmount: (float)Math.Clamp(recipe.BlurAmount, 0, MaxBlurAmount),
            LuminosityLift: (float)Math.Clamp(recipe.LuminosityOpacity * LuminosityLiftScale, 0, 1),
            Contrast: (float)Math.Clamp(1 - MatteContrastReduction * matte, 0, 1),
            Saturation: (float)Math.Clamp(1 - MatteDesaturation * matte, 0, 1));
    }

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
    /// coefficient is the identity and the offset is zero. The Win2D graph
    /// copies this transfer into its colour matrix; the software preview paths
    /// (stage fill and dust snapshot) apply it through
    /// <see cref="GlassFillTransfer.Apply"/> so all three share one formula.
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
}

/// <summary>
/// The plain affine 3-channel transfer behind the neutral Win2D fill matrix
/// (see <see cref="GlassEffectParameters.CreateTransfer"/>). Row = input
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
