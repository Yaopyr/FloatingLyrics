using System.Numerics;
using FloatingLyrics.Core.Materials;
using Microsoft.Graphics.Canvas.Effects;
using Windows.Graphics.Effects;
using Windows.UI.Composition;

namespace FloatingLyrics.App.Overlay.Rendering;

/// <summary>
/// The numeric half of the glass fill effect graph, derived from a
/// <see cref="GlyphMaterialRecipe"/> through
/// <see cref="GlassEffectParameters.FromRecipe"/> (ADR-0014). Kept free of
/// Win2D types so the mapping is unit-testable without a graphics device.
/// </summary>
/// <param name="BlurAmount">
/// Extra Gaussian blur applied to the live host backdrop, in DIPs, on top of
/// the DWM blur the host backdrop brush already carries.
/// </param>
/// <param name="LuminosityLift">
/// Additive white lift (0–1) applied to the opaque blurred backdrop inside the
/// fill. The shell overlay already carries the main haze, tint and highlight,
/// so the fill only contributes a small share of the recipe's luminosity and
/// never re-applies the tint colour.
/// </param>
public readonly record struct GlassFillEffectPlan(float BlurAmount, float LuminosityLift)
{
    /// <summary>Share of the recipe luminosity opacity contributed by the glass fill.</summary>
    public const double LuminosityLiftScale = 0.08;

    /// <summary>Upper bound of the extra blur in DIPs; keeps the effect graph bounded.</summary>
    public const double MaxBlurAmount = 24.0;

    /// <summary>Maps the recipe parameters onto the fill effect graph values.</summary>
    public static GlassFillEffectPlan FromParameters(GlassEffectParameters parameters) => new(
        (float)Math.Clamp(parameters.BlurAmount, 0, MaxBlurAmount),
        (float)Math.Clamp(parameters.LuminosityOpacity * LuminosityLiftScale, 0, 1));

    /// <summary>Convenience mapping from the immutable recipe.</summary>
    public static GlassFillEffectPlan FromRecipe(GlyphMaterialRecipe recipe) =>
        FromParameters(GlassEffectParameters.FromRecipe(recipe));
}

/// <summary>
/// Builds the Win2D effect graph wrapped around the host backdrop brush:
/// <c>HostBackdropBrush -> ColorMatrix(GaussianBlur(src))</c>. The graph is
/// only the fill inside the glyph mask; the tint, highlight and grain come
/// from the software shell overlay layer (ticket #44). A raw
/// <c>HostBackdropBrush</c> cannot be a <c>MaskBrush.Source</c>, so the effect
/// wrapper is required even when the blur amount is zero.
/// </summary>
internal static class GlassFillEffectFactory
{
    public static IGraphicsEffect Create(GlassFillEffectPlan plan)
    {
        IGraphicsEffect effect = new GaussianBlurEffect
        {
            BlurAmount = plan.BlurAmount,
            Source = new CompositionEffectSourceParameter(SourceParameterName),
        };

        if (plan.LuminosityLift > 0)
        {
            // Host backdrop output is opaque, so an additive RGB row keeps the
            // image valid premultiplied colour. A = 1 and M54 = 0 leave alpha
            // untouched; the mask brush applies the glyph coverage.
            effect = new ColorMatrixEffect
            {
                ColorMatrix = new Matrix5x4
                {
                    M11 = 1,
                    M22 = 1,
                    M33 = 1,
                    M44 = 1,
                    M51 = plan.LuminosityLift,
                    M52 = plan.LuminosityLift,
                    M53 = plan.LuminosityLift,
                    M54 = 0,
                },
                Source = effect,
            };
        }

        return effect;
    }

    /// <summary>Name of the effect source bound to the host backdrop brush.</summary>
    public const string SourceParameterName = "src";
}
