using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using FloatingLyrics.Core.Config;
using Color = System.Windows.Media.Color;
using Pen = System.Windows.Media.Pen;
using Point = System.Windows.Point;
using Brushes = System.Windows.Media.Brushes;

namespace FloatingLyrics.App.Overlay;

/// <summary>
/// Bakes each glyph string (glow + outline + fill) into cached raw pixels so
/// the render path never uses per-glyph <c>BlurEffect</c>/<c>DropShadowEffect</c>
/// or live geometry. The multilayer glow is baked from the glyph+outline
/// coverage mask: two separable true-Gaussian layers — a small-radius whitened
/// hot rim and a wide soft halo — are accumulated additively underneath the
/// outline and fill. The white-hot core is a narrow inner-edge band that fades
/// back to the original fill colour toward the glyph centre.
/// Baked glyph materials (ADR-0013) only rewrite the fill layer, while the
/// outer stroke and the glow halo keep the standard result. Inside the fill
/// the material result is blended over the standard (post-glow) pixel in
/// proportion to the material strength, so the glow's inner white-hot band
/// gives way to the material smoothly instead of jumping the moment the
/// strength leaves zero: 1% is only a slight tint and 100% is the full
/// material fill. Acrylic turns the fill into a translucent tinted fill
/// carrying fine deterministic frost grain, a soft inner-edge highlight and a
/// darkened outer rim; frosted clears the fill centre to a higher
/// translucency, keeps a crisp (relatively dense) contour, and adds finer
/// frost grain with a soft interior haze instead of a highlight band and dark
/// rim.
/// </summary>
public sealed class GlyphBitmapCache
{
    public const long DefaultBudgetBytes = 4L * 1024 * 1024;

    // Visible diffusion radius as a fraction of the font size at full strength.
    // ADR-0012: 100% ≈ 45% of font size; the default 50% strength lands near
    // the documented ~30% because the radius follows sqrt(strength).
    private const double HaloRadiusFraction = 0.45;

    // The hot rim hugs the glyph edge at a smaller radius than the halo.
    private const double HotRadiusFraction = 0.09;

    // Inner white-hot band width as a fraction of the font size (5–8% per ADR-0012).
    private const double InnerBandFraction = 0.065;

    // Additive share between the edge rim and the wide halo.
    private const double RimShare = 0.6;
    private const double HaloShare = 0.4;

    // How far the rim colour is pulled toward white for the hot edge line.
    private const double RimWhiteMix = 0.35;

    // Max white mix for the inner edge band at full strength.
    private const double InnerHotMix = 0.5;

    // A Gaussian keeps ~99.7% of its mass within 3 sigma, so the visible
    // radius maps to 3 sigma and the kernel truncates there.
    private const double SigmaExtent = 3.0;

    // ---- Baked acrylic material (ADR-0013) ----
    // Core fill opacity at 100% strength. There is deliberately no readability
    // floor: 100% may be highly transparent and the user balances legibility
    // with outline, glow or a lower strength.
    private const double MaterialMinCoreAlpha = 0.12;

    // Zero-mean alpha grain amplitude at full strength (scaled by strength).
    private const double MaterialGrainAmplitude = 0.16;

    // Soft inner highlight band width as a fraction of the font size.
    private const double MaterialEdgeBandFraction = 0.05;

    // White mix at the highlight peak and darkening at the outer rim, at full strength.
    private const double MaterialHighlightMix = 0.38;
    private const double MaterialRimDarken = 0.45;

    // ---- Baked frosted material (ADR-0013) ----
    // Centre fill opacity at full strength: more translucent than the acrylic
    // core so the glyph reads as clear frosted glass instead of a matte slab.
    // There is no readability floor here either.
    private const double FrostedMinCoreAlpha = 0.06;

    // Contour fill opacity at full strength: the fill stays comparatively dense
    // at the glyph contour so the silhouette stays crisp while only the
    // interior clears out.
    private const double FrostedContourAlpha = 0.78;

    // Soft interior transition from the crisp contour to the clear centre, as
    // a fraction of the font size (wider and softer than acrylic's band).
    private const double FrostedTransitionFraction = 0.06;

    // Fine frost grain amplitude at full strength; finer than the acrylic grain.
    private const double FrostedGrainAmplitude = 0.08;

    // Soft white mist mixed into the fill at full strength; it thickens toward
    // the contour (no narrow highlight peak and no dark outer rim).
    private const double FrostedHazeMix = 0.12;

    // Salt folded into the grain seed so frosted grain differs from acrylic
    // grain for the same text and style.
    private const uint FrostedSeedSalt = 0x9E3779B9u;

    /// <summary>Folds the glyph text and style into a deterministic grain seed.</summary>
    private static uint MaterialSeed(string text, GlyphStyle style)
    {
        unchecked
        {
            var hash = 2166136261u;
            foreach (var ch in text)
            {
                hash = (hash ^ ch) * 16777619u;
            }

            hash = (hash ^ (uint)style.Color.R) * 16777619u;
            hash = (hash ^ (uint)style.Color.G) * 16777619u;
            hash = (hash ^ (uint)style.Color.B) * 16777619u;
            hash = (hash ^ (uint)style.Color.A) * 16777619u;
            hash = (hash ^ (uint)BitConverter.SingleToInt32Bits((float)style.FontSize)) * 16777619u;
            hash = (hash ^ (uint)BitConverter.DoubleToInt64Bits(style.DpiScale)) * 16777619u;
            foreach (var ch in style.FontFamily)
            {
                hash = (hash ^ ch) * 16777619u;
            }

            return hash;
        }
    }

    /// <summary>Deterministic per-pixel unit value in [0, 1) for the frost grain.</summary>
    private static double HashToUnit(uint seed, int x, int y)
    {
        unchecked
        {
            var hash = seed ^ ((uint)x * 374761393u) ^ ((uint)y * 668265263u);
            hash = (hash ^ (hash >> 13)) * 1274126177u;
            hash ^= hash >> 16;
            return (hash & 0xFFFFFF) / 16777216.0;
        }
    }

    /// <summary>Smoothstep that clamps outside [edge0, edge1].</summary>
    private static double SmoothStep(double edge0, double edge1, double value)
    {
        var t = Math.Clamp((value - edge0) / (edge1 - edge0), 0, 1);
        return t * t * (3 - 2 * t);
    }

    private static double MaterialStrengthOf(GlyphStyle style) => AppearanceConfig.ClampMaterialStrength(style.MaterialStrength);

    private readonly TextMeasurer _measurer = new();
    private readonly Dictionary<Key, LinkedListNode<Entry>> _map = new();
    private readonly LinkedList<Entry> _order = new();

    public GlyphBitmapCache(long budgetBytes = DefaultBudgetBytes)
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(budgetBytes);
        BudgetBytes = budgetBytes;
    }

    /// <summary>
    /// Soft byte budget for the baked bitmaps; eviction follows LRU order until
    /// the estimate fits again. An entry larger than the whole budget is not
    /// retained.
    /// </summary>
    public long BudgetBytes { get; }

    /// <summary>
    /// Sum of <c>PixelWidth * PixelHeight * 4</c> over the retained bitmaps.
    /// </summary>
    public long EstimatedBytes { get; private set; }

    public GlyphBitmap Get(string text, GlyphStyle style)
    {
        ArgumentNullException.ThrowIfNull(style);

        var key = new Key(text ?? string.Empty, style);
        if (_map.TryGetValue(key, out var existing))
        {
            _order.Remove(existing);
            _order.AddFirst(existing);
            return existing.Value.Bitmap;
        }

        var bitmap = Render(key.Text, style);
        var entry = new Entry(key, bitmap, EntryBytes(bitmap));
        var node = _order.AddFirst(entry);
        _map[key] = node;
        EstimatedBytes += entry.Bytes;
        Trim();
        return bitmap;
    }

    public void Clear()
    {
        _map.Clear();
        _order.Clear();
        EstimatedBytes = 0;
    }

    internal static double ComputePadding(GlyphStyle style)
    {
        var haloRadius = style.GlowStrength > 0 ? HaloRadius(style) : 0;
        return Math.Ceiling(haloRadius + style.OutlineThickness + 1);
    }

    /// <summary>
    /// Outer soft-halo radius in DIPs for the given style; 0 when off. The
    /// radius scales with sqrt(strength): 100% → 0.45×font size, 50% ≈ 0.30×.
    /// </summary>
    internal static double HaloRadius(GlyphStyle style)
    {
        var strength = Math.Clamp(style.GlowStrength, 0, 1);
        return style.FontSize * HaloRadiusFraction * Math.Sqrt(strength);
    }

    private void Trim()
    {
        while (EstimatedBytes > BudgetBytes && _order.Last is { } last)
        {
            _map.Remove(last.Value.Key);
            _order.RemoveLast();
            EstimatedBytes -= last.Value.Bytes;
        }
    }

    private static long EntryBytes(GlyphBitmap bitmap) => bitmap.Pixels.Length;

    private GlyphBitmap Render(string text, GlyphStyle style)
    {
        var metrics = _measurer.Measure(text, style);
        var padding = ComputePadding(style);
        var widthDip = Math.Max(1, metrics.Width + padding * 2);
        var heightDip = Math.Max(1, metrics.Height + padding * 2);
        var dpi = Math.Max(0.1, style.DpiScale);
        var pixelWidth = Math.Max(1, (int)Math.Ceiling(widthDip * dpi));
        var pixelHeight = Math.Max(1, (int)Math.Ceiling(heightDip * dpi));

        var baseLayer = RenderLayer(text, style, pixelWidth, pixelHeight, padding, mask: false, includeStroke: true);
        var basePixels = CopyPixels(baseLayer, pixelWidth, pixelHeight);
        float[]? fillCoverage = null;
        byte[] pixels;
        if (style.GlowStrength <= 0)
        {
            pixels = basePixels;
        }
        else
        {
            var maskLayer = RenderLayer(text, style, pixelWidth, pixelHeight, padding, mask: true, includeStroke: true);
            var coverage = ExtractCoverage(maskLayer, pixelWidth, pixelHeight);
            // The inner white-hot band hugs the fill edge, so it is measured from
            // a fill-only mask; the outline stroke stays outside the band.
            var fillMaskLayer = RenderLayer(text, style, pixelWidth, pixelHeight, padding, mask: true, includeStroke: false);
            fillCoverage = ExtractCoverage(fillMaskLayer, pixelWidth, pixelHeight);
            pixels = BakeGlow(basePixels, coverage, fillCoverage, style, pixelWidth, pixelHeight, dpi);
        }

        // Standard, or any material at zero strength, keeps the baseline bake
        // byte for byte: the material pass is skipped entirely. A positive
        // strength blends the material fill over the standard result, so the
        // glow band and outline fade into the material smoothly rather than
        // being overwritten the moment the strength leaves zero.
        var material = style.Material;
        if ((material == GlyphMaterial.Acrylic || material == GlyphMaterial.Frosted) && MaterialStrengthOf(style) > 0)
        {
            fillCoverage ??= ExtractCoverage(
                RenderLayer(text, style, pixelWidth, pixelHeight, padding, mask: true, includeStroke: false),
                pixelWidth,
                pixelHeight);
            var strokeOnly = CopyPixels(
                RenderLayer(text, style, pixelWidth, pixelHeight, padding, mask: false, includeStroke: true, includeFill: false),
                pixelWidth,
                pixelHeight);
            pixels = material == GlyphMaterial.Acrylic
                ? ApplyAcrylic(pixels, fillCoverage, strokeOnly, style, text, pixelWidth, dpi)
                : ApplyFrosted(pixels, fillCoverage, strokeOnly, style, text, pixelWidth, dpi);
        }

        return new GlyphBitmap(pixels, pixelWidth, pixelHeight, pixelWidth / dpi, pixelHeight / dpi);
    }

    private static RenderTargetBitmap RenderLayer(
        string text,
        GlyphStyle style,
        int pixelWidth,
        int pixelHeight,
        double padding,
        bool mask,
        bool includeStroke,
        bool includeFill = true)
    {
        var visual = new DrawingVisual();
        using (var context = visual.RenderOpen())
        {
            var formatted = TextMeasurer.Build(text, style);
            var geometry = formatted.BuildGeometry(new Point(padding, padding));
            if (geometry.CanFreeze)
            {
                geometry.Freeze();
            }

            // Shared non-negative outline thickness for both the coverage
            // mask and the visible base layer, so the two strokes coincide.
            var outlineThickness = Math.Max(style.OutlineThickness, 0);

            if (mask)
            {
                // Coverage mask: opaque white glyph fill, plus the outline
                // stroke when requested (the glow emits from the whole contour).
                if (includeStroke && outlineThickness > 0)
                {
                    var maskPen = new Pen(Brushes.White, outlineThickness * 2);
                    maskPen.Freeze();
                    context.DrawGeometry(Brushes.White, maskPen, geometry);
                }
                else
                {
                    context.DrawGeometry(Brushes.White, null, geometry);
                }
            }
            else
            {
                if (outlineThickness > 0)
                {
                    var pen = new Pen(new SolidColorBrush(style.OutlineColor), outlineThickness * 2);
                    pen.Freeze();
                    context.DrawGeometry(null, pen, geometry);
                }

                if (includeFill)
                {
                    var fill = new SolidColorBrush(style.Color);
                    fill.Freeze();
                    context.DrawGeometry(fill, null, geometry);
                }
            }
        }

        var dpi = Math.Max(0.1, style.DpiScale);
        var target = new RenderTargetBitmap(
            pixelWidth,
            pixelHeight,
            96 * dpi,
            96 * dpi,
            PixelFormats.Pbgra32);
        target.Render(visual);
        return target;
    }

    private static byte[] BakeGlow(
        byte[] basePixels,
        float[] coverage,
        float[] fillCoverage,
        GlyphStyle style,
        int width,
        int height,
        double dpi)
    {
        var strength = Math.Clamp(style.GlowStrength, 0, 1);
        var sqrtStrength = Math.Sqrt(strength);
        var hotSigma = Math.Max(0.5, style.FontSize * HotRadiusFraction * sqrtStrength / SigmaExtent * dpi);
        var haloSigma = Math.Max(0.5, HaloRadius(style) / SigmaExtent * dpi);
        var innerSigma = Math.Max(0.5, style.FontSize * InnerBandFraction / SigmaExtent * dpi);

        var hot = GaussianBlur(coverage, width, height, hotSigma);
        var soft = GaussianBlur(coverage, width, height, haloSigma);
        var inner = GaussianBlur(fillCoverage, width, height, innerSigma);

        var color = style.Color;
        // Rim colour is pulled toward the white-hot line; the halo keeps hue.
        var rimR = 255 * RimWhiteMix + color.R * (1 - RimWhiteMix);
        var rimG = 255 * RimWhiteMix + color.G * (1 - RimWhiteMix);
        var rimB = 255 * RimWhiteMix + color.B * (1 - RimWhiteMix);

        var outlineActive = style.OutlineThickness > 0;
        var outlineColor = style.OutlineColor;

        var pixels = (byte[])basePixels.Clone();
        for (var i = 0; i < coverage.Length; i++)
        {
            if (coverage[i] > 0.5f)
            {
                BrightenInterior(pixels, i, inner[i], strength, outlineActive, outlineColor);
                continue;
            }

            var rim = strength * RimShare * hot[i];
            var halo = strength * HaloShare * soft[i];
            if (rim <= 0 && halo <= 0)
            {
                continue;
            }

            var idx = i * 4;
            // Additive accumulation over the transparent layer, premultiplied BGRA.
            pixels[idx + 2] = (byte)Math.Clamp(255 * (rim * rimR / 255.0 + halo * color.R / 255.0), 0, 255);
            pixels[idx + 1] = (byte)Math.Clamp(255 * (rim * rimG / 255.0 + halo * color.G / 255.0), 0, 255);
            pixels[idx] = (byte)Math.Clamp(255 * (rim * rimB / 255.0 + halo * color.B / 255.0), 0, 255);
            pixels[idx + 3] = (byte)Math.Clamp(255 * (rim + halo), 0, 255);
        }

        return pixels;
    }

    /// <summary>
    /// Bakes the acrylic fill layer over the standard result. Only pixels the
    /// fill covers are rewritten: the outer stroke ring and the glow halo keep
    /// the standard pixels, so the halo is never clipped at the fill edge.
    /// Inside the fill the result is the translucent tinted material fill
    /// composited over the outer share of the outline
    /// (<c>stroke × (1 − fillCoverage)</c>), so the inner half of the outline
    /// can never show through the translucent fill, and then blended over the
    /// standard (post-glow) pixel in proportion to the strength: the glow's
    /// inner white-hot band gives way to the material gradually instead of
    /// jumping the moment the strength leaves zero. All channels stay
    /// premultiplied because every channel is bounded by the output alpha.
    /// </summary>
    private static byte[] ApplyAcrylic(
        byte[] pixels,
        float[] fillCoverage,
        byte[] strokePixels,
        GlyphStyle style,
        string text,
        int width,
        double dpi)
    {
        var strength = MaterialStrengthOf(style);

        // Higher strength means a more transparent core, stronger grain and a
        // stronger edge treatment; all three scale monotonically with strength,
        // and CompositeMaterialFill blends the result over the standard pixel
        // by the same strength so the takeover stays monotonic too.
        var coreAlpha = 1 - (1 - MaterialMinCoreAlpha) * strength;
        var grainAmplitude = MaterialGrainAmplitude * strength;
        var highlightMix = MaterialHighlightMix * strength;
        var rimDarken = MaterialRimDarken * strength;

        var bandSigma = Math.Max(0.5, style.FontSize * MaterialEdgeBandFraction / SigmaExtent * dpi);
        var smoothed = GaussianBlur(fillCoverage, width, fillCoverage.Length / width, bandSigma);

        var seed = MaterialSeed(text, style);
        var color = style.Color;

        return CompositeMaterialFill(pixels, fillCoverage, strokePixels, strength, index =>
        {
            var coverage = fillCoverage[index];
            var band = smoothed[index];

            // Soft highlight peaks a little inside the fill edge; the outer rim
            // right at the contour is darkened for the matte slab feel.
            var highlight = SmoothStep(0.60, 0.80, band) * (1 - SmoothStep(0.88, 0.97, band));
            var rim = (1 - SmoothStep(0.70, 1.0, band)) * rimDarken;
            var lift = highlight * highlightMix;

            // Deterministic zero-mean frost grain modulates only alpha, so the
            // hue stays owned by the fill colour.
            var grain = HashToUnit(seed, index % width, index / width) * 2 - 1;
            var alpha = Math.Clamp((coreAlpha + grain * grainAmplitude) * coverage, 0, 1);

            return new MaterialFill(
                alpha,
                (color.R / 255.0 * (1 - lift) + lift) * (1 - rim),
                (color.G / 255.0 * (1 - lift) + lift) * (1 - rim),
                (color.B / 255.0 * (1 - lift) + lift) * (1 - rim));
        });
    }

    /// <summary>
    /// Bakes the frosted fill layer over the standard result. Like acrylic,
    /// only pixels the fill covers are rewritten, the outer stroke ring and
    /// glow halo keep the standard pixels, and the fill is composited over the
    /// outer share of the outline only (<c>stroke × (1 − fillCoverage)</c>),
    /// so the inner half of the outline never shows through; the result is then
    /// blended over the standard pixel in proportion to the strength. The
    /// frosted look is a clear centre (higher translucency than acrylic), a
    /// comparatively dense contour that holds the glyph silhouette crisp, fine
    /// deterministic frost grain, and a soft white mist that thickens toward the
    /// contour instead of acrylic's narrow highlight band and dark outer rim.
    /// </summary>
    private static byte[] ApplyFrosted(
        byte[] pixels,
        float[] fillCoverage,
        byte[] strokePixels,
        GlyphStyle style,
        string text,
        int width,
        double dpi)
    {
        var strength = MaterialStrengthOf(style);

        // Higher strength clears the centre further, lowers the contour
        // density, and raises grain and mist amplitude; all scale monotonically.
        var coreAlpha = 1 - (1 - FrostedMinCoreAlpha) * strength;
        var contourAlpha = 1 - (1 - FrostedContourAlpha) * strength;
        var grainAmplitude = FrostedGrainAmplitude * strength;
        var haze = FrostedHazeMix * strength;

        var bandSigma = Math.Max(0.5, style.FontSize * FrostedTransitionFraction / SigmaExtent * dpi);
        var smoothed = GaussianBlur(fillCoverage, width, fillCoverage.Length / width, bandSigma);

        var seed = MaterialSeed(text, style) ^ FrostedSeedSalt;
        var color = style.Color;

        return CompositeMaterialFill(pixels, fillCoverage, strokePixels, strength, index =>
        {
            var coverage = fillCoverage[index];
            var band = smoothed[index];

            // Dense at the contour, fading softly to the clear centre.
            var contour = 1 - SmoothStep(0.55, 0.90, band);
            var baseAlpha = coreAlpha + (contourAlpha - coreAlpha) * contour;

            // Deterministic zero-mean frost grain modulates only alpha, so the
            // hue stays owned by the fill colour.
            var grain = HashToUnit(seed, index % width, index / width) * 2 - 1;
            var alpha = Math.Clamp((baseAlpha + grain * grainAmplitude) * coverage, 0, 1);

            // Soft white mist, slightly thicker toward the contour; far milder
            // than acrylic's edge highlight and with no rim darkening.
            var mist = haze * (0.5 + 0.5 * contour);
            return new MaterialFill(
                alpha,
                color.R / 255.0 * (1 - mist) + mist,
                color.G / 255.0 * (1 - mist) + mist,
                color.B / 255.0 * (1 - mist) + mist);
        });
    }

    /// <summary>
    /// One material fill pixel: the fill's alpha (0–1) and its straight,
    /// non-premultiplied tint channels (0–1).
    /// </summary>
    private readonly record struct MaterialFill(double Alpha, double TintR, double TintG, double TintB);

    /// <summary>
    /// Shared per-pixel compositor for both baked materials. Pixels outside the
    /// fill (<c>coverage &lt;= 0</c>) are left byte-identical to the standard
    /// result, so the outer stroke ring and the glow halo are untouched. For a
    /// covered pixel the material fill is composited over the share of the
    /// outline outside the fill only (the inner half of the stroke is dropped so
    /// it cannot bleed through the translucent fill), then blended over the
    /// standard (post-glow) pixel in proportion to <paramref name="strength"/>:
    /// 0 would be exactly standard, a tiny strength is only a slight material
    /// tint, and 1 is the full material result. Blending two premultiplied
    /// pixels channel by channel stays premultiplied because each channel of
    /// both inputs is bounded by its alpha.
    /// </summary>
    private static byte[] CompositeMaterialFill(
        byte[] standardPixels,
        float[] fillCoverage,
        byte[] strokePixels,
        double strength,
        Func<int, MaterialFill> fillAt)
    {
        var standardShare = 1 - strength;
        var result = (byte[])standardPixels.Clone();
        for (var i = 0; i < fillCoverage.Length; i++)
        {
            var coverage = fillCoverage[i];
            if (coverage <= 0)
            {
                // Outside the fill: outer stroke ring and glow halo stay as standard.
                continue;
            }

            var fill = fillAt(i);
            var idx = i * 4;

            // Only the share of the outline outside the fill survives under it;
            // the covered share (the inner half of the stroke) is dropped.
            var outside = 1 - coverage;
            var bgB = strokePixels[idx] / 255.0 * outside;
            var bgG = strokePixels[idx + 1] / 255.0 * outside;
            var bgR = strokePixels[idx + 2] / 255.0 * outside;
            var bgA = strokePixels[idx + 3] / 255.0 * outside;

            var remain = 1 - fill.Alpha;
            var materialB = fill.Alpha * fill.TintB + bgB * remain;
            var materialG = fill.Alpha * fill.TintG + bgG * remain;
            var materialR = fill.Alpha * fill.TintR + bgR * remain;
            var materialA = fill.Alpha + bgA * remain;

            result[idx] = ToByte(standardShare * (standardPixels[idx] / 255.0) + strength * materialB);
            result[idx + 1] = ToByte(standardShare * (standardPixels[idx + 1] / 255.0) + strength * materialG);
            result[idx + 2] = ToByte(standardShare * (standardPixels[idx + 2] / 255.0) + strength * materialR);
            result[idx + 3] = ToByte(standardShare * (standardPixels[idx + 3] / 255.0) + strength * materialA);
        }

        return result;
    }

    private static byte ToByte(double value) => (byte)Math.Clamp(Math.Round(value * 255.0), 0, 255);

    private static void BrightenInterior(
        byte[] pixels,
        int index,
        float innerCoverage,
        double strength,
        bool outlineActive,
        Color outlineColor)
    {
        var idx = index * 4;
        if (pixels[idx + 3] == 0)
        {
            return;
        }

        var r = pixels[idx + 2];
        var g = pixels[idx + 1];
        var b = pixels[idx];

        // Keep the outline stroke untouched. A stroke pixel is identified by
        // closeness to the configured outline colour, not by darkness alone:
        // a dark interior fill must still receive the white-hot band.
        if (outlineActive && IsOutlineStroke(r, g, b, outlineColor))
        {
            return;
        }

        // Only the narrow band hugging the inner edge brightens; deep inside
        // the glyph the band factor fades to zero, so the fill keeps its colour.
        var k = InnerHotMix * InnerBandFactor(innerCoverage) * strength;
        if (k <= 0)
        {
            return;
        }

        pixels[idx + 2] = (byte)(r * (1 - k) + 255 * k);
        pixels[idx + 1] = (byte)(g * (1 - k) + 255 * k);
        pixels[idx] = (byte)(b * (1 - k) + 255 * k);
    }

    /// <summary>
    /// Maps the eroded coverage (1 deep inside the glyph, falling toward the
    /// edge) onto a 0..1 smooth band factor: 1 right at the inner edge, 0 in
    /// the deep interior.
    /// </summary>
    private static double InnerBandFactor(float innerCoverage)
    {
        const float deep = 0.85f;
        const float edge = 0.55f;
        var t = Math.Clamp((deep - innerCoverage) / (deep - edge), 0f, 1f);
        return t * t * (3 - 2 * t);
    }

    private static bool IsOutlineStroke(byte r, byte g, byte b, Color outline)
    {
        const int tolerance = 48;
        return Math.Abs(r - outline.R) <= tolerance &&
               Math.Abs(g - outline.G) <= tolerance &&
               Math.Abs(b - outline.B) <= tolerance;
    }

    private static float[] ExtractCoverage(RenderTargetBitmap bitmap, int width, int height)
    {
        var pixels = CopyPixels(bitmap, width, height);
        var coverage = new float[width * height];
        for (var i = 0; i < coverage.Length; i++)
        {
            coverage[i] = pixels[i * 4 + 3] / 255f;
        }

        return coverage;
    }

    private static byte[] CopyPixels(RenderTargetBitmap bitmap, int width, int height)
    {
        var stride = width * 4;
        var pixels = new byte[stride * height];
        bitmap.CopyPixels(pixels, stride, 0);
        return pixels;
    }

    /// <summary>
    /// Separable Gaussian blur with a kernel truncated at 3 sigma; border
    /// samples are replicated so the falloff stays smooth at the bitmap edge.
    /// </summary>
    private static float[] GaussianBlur(float[] source, int width, int height, double sigmaPixels)
    {
        if (sigmaPixels < 0.5)
        {
            return (float[])source.Clone();
        }

        var radius = (int)Math.Ceiling(SigmaExtent * sigmaPixels);
        var weights = new float[2 * radius + 1];
        double total = 0;
        for (var k = -radius; k <= radius; k++)
        {
            var weight = Math.Exp(-(k * k) / (2 * sigmaPixels * sigmaPixels));
            weights[k + radius] = (float)weight;
            total += weight;
        }

        for (var k = 0; k < weights.Length; k++)
        {
            weights[k] = (float)(weights[k] / total);
        }

        var tmp = new float[source.Length];
        var output = new float[source.Length];

        // Horizontal pass.
        for (var y = 0; y < height; y++)
        {
            var row = y * width;
            for (var x = 0; x < width; x++)
            {
                double sum = 0;
                for (var k = -radius; k <= radius; k++)
                {
                    var sx = Math.Clamp(x + k, 0, width - 1);
                    sum += weights[k + radius] * source[row + sx];
                }

                tmp[row + x] = (float)sum;
            }
        }

        // Vertical pass.
        for (var x = 0; x < width; x++)
        {
            for (var y = 0; y < height; y++)
            {
                double sum = 0;
                for (var k = -radius; k <= radius; k++)
                {
                    var sy = Math.Clamp(y + k, 0, height - 1);
                    sum += weights[k + radius] * tmp[sy * width + x];
                }

                output[y * width + x] = (float)sum;
            }
        }

        return output;
    }

    private readonly record struct Key(string Text, GlyphStyle Style);

    private sealed record Entry(Key Key, GlyphBitmap Bitmap, long Bytes);
}
