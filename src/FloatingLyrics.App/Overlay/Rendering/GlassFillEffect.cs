using FloatingLyrics.Core.Materials;
using Microsoft.Graphics.Canvas.Effects;
using Windows.Graphics.Effects;
using Windows.UI.Composition;

namespace FloatingLyrics.App.Overlay.Rendering;

/// <summary>
/// Win2D half of the glass fill effect (ADR-0014): builds
/// <c>GaussianBlur(extra blur) → ColorMatrix(lift + matte)</c> from the pure
/// <see cref="GlassEffectParameters"/> mapping in Core, which is the single
/// recipe → effect-parameter conversion shared by the desktop graph, the dust
/// snapshot and the settings stage. The graph is only the neutral fill inside
/// the glyph mask; the per-glyph tint, haze, clear-coat highlight, edge
/// refraction, chromatic dispersion, grain, outer stroke and glow come from
/// the software shell overlay layer.
/// </summary>
internal static class GlassFillEffectFactory
{
    /// <summary>
    /// Builds the Win2D effect graph wrapped around the host backdrop brush:
    /// <c>HostBackdropBrush → GaussianBlur(extra blur) → ColorMatrix(lift + matte)</c>.
    /// A raw <c>HostBackdropBrush</c> cannot be a <c>MaskBrush.Source</c>, so
    /// the effect wrapper is required even when the blur amount is zero.
    /// </summary>
    public static IGraphicsEffect Create(GlassEffectParameters plan)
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
            ColorMatrix = BuildColorMatrix(plan.CreateTransfer()),
            Source = effect,
        };

        return effect;
    }

    /// <summary>
    /// Copies the pure affine transfer into the Win2D colour matrix: the
    /// colour rows carry the matte transfer and the neutral lift; alpha passes
    /// through unchanged (opaque host backdrop, fourth column zero).
    /// </summary>
    public static Matrix5x4 BuildColorMatrix(in GlassFillTransfer transfer) => new()
    {
        M11 = transfer.M11,
        M12 = transfer.M12,
        M13 = transfer.M13,
        M21 = transfer.M21,
        M22 = transfer.M22,
        M23 = transfer.M23,
        M31 = transfer.M31,
        M32 = transfer.M32,
        M33 = transfer.M33,
        M44 = 1f,
        M51 = transfer.Offset,
        M52 = transfer.Offset,
        M53 = transfer.Offset,
    };

    /// <summary>Name of the effect source bound to the host backdrop brush.</summary>
    public const string SourceParameterName = "src";
}
