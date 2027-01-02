using FloatingLyrics.Core.Materials;

namespace FloatingLyrics.App.Overlay.Rendering;

/// <summary>
/// Builds the software snapshot the dust exit dissolves for a real-glass line
/// (ADR-0014). A glass line has no opaque software frame to hand to
/// <see cref="DustExit"/>: its surface holds the white fill mask, the shell
/// overlay and the recipe, while the glyph fill itself is the live host
/// backdrop behind the window, which software cannot capture.
/// <para>
/// The snapshot therefore composites the exact last glass frame — the fill
/// mask and the shell overlay (tint/haze, clear-coat, edge optics, grain, outer
/// stroke, glow) as produced by <see cref="LineCompositor.RenderGlass"/> — over
/// a representative translucent fill: the glyph colour lifted toward white by
/// the recipe haze at the clean material-fallback opacity
/// (<c>1 − recipe.Translucency</c>). Because the dust surface is a layered
/// window, that translucent fill lets the real desktop show through the
/// dissolving particles, which reads close to glass while the particles fly.
/// This substitution of the live blurred backdrop is a documented
/// approximation; the exit itself is the real dust dissolve, never a fade.
/// </para>
/// </summary>
internal static class GlassDustSnapshot
{
    /// <summary>
    /// Composites the last glass frame into a top-down premultiplied BGRA32
    /// snapshot of <paramref name="width"/> × <paramref name="height"/>:
    /// the shell <paramref name="overlay"/> over the representative translucent
    /// glyph-colour fill masked by the white <paramref name="mask"/> coverage.
    /// Every channel is clamped to alpha before rounding, so the result is a
    /// valid premultiplied frame for <see cref="DustExit.Create"/>.
    /// </summary>
    public static byte[] Compose(
        ReadOnlySpan<byte> mask,
        int maskStride,
        ReadOnlySpan<byte> overlay,
        int overlayStride,
        int width,
        int height,
        GlyphMaterialRecipe recipe,
        byte colorR,
        byte colorG,
        byte colorB)
    {
        ArgumentNullException.ThrowIfNull(recipe);
        ArgumentOutOfRangeException.ThrowIfLessThan(width, 1);
        ArgumentOutOfRangeException.ThrowIfLessThan(height, 1);
        if (maskStride < width * 4)
        {
            throw new ArgumentOutOfRangeException(nameof(maskStride), "The mask stride is smaller than the pixel width.");
        }

        if (overlayStride < width * 4)
        {
            throw new ArgumentOutOfRangeException(nameof(overlayStride), "The overlay stride is smaller than the pixel width.");
        }

        if (mask.Length < maskStride * height)
        {
            throw new ArgumentException("The mask is smaller than its pixel size.", nameof(mask));
        }

        if (overlay.Length < overlayStride * height)
        {
            throw new ArgumentException("The overlay is smaller than its pixel size.", nameof(overlay));
        }

        // Same haze lift the clean material fallback applies to its tint, so
        // the stand-in fill keeps the material's whiteness (more for frosted).
        var hazeMix = Math.Clamp(recipe.LuminosityOpacity * GlyphBitmapCache.MaterialHazeWhiteMix, 0, 1);
        var fillOpacity = Math.Clamp(1 - recipe.Translucency, 0, 1);
        var baseR = colorR / 255.0;
        var baseG = colorG / 255.0;
        var baseB = colorB / 255.0;
        var straightR = baseR + (1 - baseR) * hazeMix;
        var straightG = baseG + (1 - baseG) * hazeMix;
        var straightB = baseB + (1 - baseB) * hazeMix;

        var snapshot = new byte[width * height * 4];
        for (var y = 0; y < height; y++)
        {
            var maskRow = y * maskStride;
            var overlayRow = y * overlayStride;
            var destinationRow = y * width * 4;
            for (var x = 0; x < width; x++)
            {
                var m = maskRow + x * 4;
                var o = overlayRow + x * 4;
                var d = destinationRow + x * 4;
                var coverage = mask[m + 3] / 255.0;
                var overlayAlpha = overlay[o + 3] / 255.0;
                var remain = 1 - overlayAlpha;

                var outB = overlay[o] / 255.0;
                var outG = overlay[o + 1] / 255.0;
                var outR = overlay[o + 2] / 255.0;
                var outA = overlayAlpha;
                if (coverage > 0 && fillOpacity > 0)
                {
                    var fillAlpha = coverage * fillOpacity;
                    outB += straightB * fillAlpha * remain;
                    outG += straightG * fillAlpha * remain;
                    outR += straightR * fillAlpha * remain;
                    outA += fillAlpha * remain;
                }

                snapshot[d] = ToByte(outB, outA);
                snapshot[d + 1] = ToByte(outG, outA);
                snapshot[d + 2] = ToByte(outR, outA);
                snapshot[d + 3] = (byte)Math.Clamp((int)Math.Round(outA * 255.0), 0, 255);
            }
        }

        return snapshot;
    }

    private static byte ToByte(double value, double alpha)
    {
        var clamped = Math.Clamp(value, 0, Math.Clamp(alpha, 0, 1));
        return (byte)Math.Clamp((int)Math.Round(clamped * 255.0), 0, 255);
    }
}
