using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using FloatingLyrics.Core.Config;
using FloatingLyrics.Core.Materials;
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
/// Baked material modes (ADR-0014) only rewrite the fill layer, while the
/// outer stroke and the glow halo keep the standard result. Inside the fill
/// the material result is blended over the standard (post-glow) pixel in
/// proportion to the material strength, so the glow's inner white-hot band
/// gives way to the material smoothly instead of jumping the moment the
/// strength leaves zero: 1% is only a slight tint and 100% is the full
/// material fill. This ticket bakes the <see cref="GlyphRenderMode.MaterialFallback"/>
/// look and routes <see cref="GlyphRenderMode.Glass"/> through the same clean
/// fallback until the glass layers land: a smooth tinted/matte translucent
/// fill (alpha follows coverage times the recipe opacity only — no per-pixel
/// alpha noise and no pinholes), a directional top/left micro-highlight from
/// the coverage gradient (no 360° rim, no dirty inner rim darkening) and very
/// light deterministic grain that only perturbs the colour channels.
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

    // ---- Clean baked material fallback (ADR-0014) ----
    // The fallback fill is a smooth translucent tinted/matte layer: alpha
    // follows coverage times the recipe opacity only (no alpha noise, no
    // pinholes), the top/left micro-highlight comes from the coverage
    // gradient (no 360° rim, no dirty inner rim darkening) and the grain only
    // perturbs the straight colour at a very low amplitude.

    // Sigma of the coverage gradient that drives the directional highlight, as
    // a fraction of the font size (over the 3-sigma kernel extent).
    private const double FallbackHighlightSigmaFraction = 0.03;

    // Share of the left edge relative to the top edge: the light comes mostly
    // from above, with a weaker share from the left.
    private const double FallbackLeftLightShare = 0.55;

    // The positive coverage gradient maps onto the 0..1 highlight through this
    // smoothstep window; only top/left facing edges clear the start.
    private const double FallbackHighlightStart = 0.08;
    private const double FallbackHighlightFull = 0.55;

    // White mix scales for the haze/luminosity layer and the clear-coat sheen.
    private const double FallbackHazeWhiteMix = 0.45;
    private const double FallbackSheenWhiteMix = 0.55;

    // Straight-colour amplitude scale for the light grain (multiplied by the
    // recipe noise opacity); grain never touches alpha.
    private const double FallbackGrainScale = 0.6;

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

    private static double MaterialStrengthOf(GlyphStyle style) => GlyphMaterialPolicy.NormalizeStrength(style.MaterialStrength);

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

    public GlyphBitmap Get(string text, GlyphStyle style) => Get(text, style, GlyphBitmapLayer.Composite);

    /// <summary>
    /// Gets the baked bitmap for one layer of a glyph. Only
    /// <see cref="GlyphBitmapLayer.Composite"/> is baked today; the reserved
    /// glass layers throw <see cref="NotSupportedException"/> instead of ever
    /// returning the composite bake, so their cache entries stay isolated.
    /// </summary>
    public GlyphBitmap Get(string text, GlyphStyle style, GlyphBitmapLayer layer)
    {
        ArgumentNullException.ThrowIfNull(style);

        var key = new Key(text ?? string.Empty, style, layer);
        if (_map.TryGetValue(key, out var existing))
        {
            _order.Remove(existing);
            _order.AddFirst(existing);
            return existing.Value.Bitmap;
        }

        var bitmap = Render(key.Text, style, layer);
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

    private GlyphBitmap Render(string text, GlyphStyle style, GlyphBitmapLayer layer)
    {
        if (layer != GlyphBitmapLayer.Composite)
        {
            throw new NotSupportedException(
                $"Glyph layer {layer} is reserved for the glass layers and is not baked yet.");
        }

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
        // byte for byte: the material pass is skipped entirely. In a material
        // render mode (Glass or MaterialFallback) a positive strength blends
        // the clean fallback fill over the standard result, so the glow band
        // and outline fade into the material smoothly rather than being
        // overwritten the moment the strength leaves zero. Glass is routed
        // through the same clean fallback until the real glass layers land.
        var material = style.Material;
        var materialStrength = MaterialStrengthOf(style);
        if (style.RenderMode != GlyphRenderMode.Standard
            && (material == GlyphMaterial.Acrylic || material == GlyphMaterial.Frosted)
            && materialStrength > 0)
        {
            fillCoverage ??= ExtractCoverage(
                RenderLayer(text, style, pixelWidth, pixelHeight, padding, mask: true, includeStroke: false),
                pixelWidth,
                pixelHeight);
            var strokeOnly = CopyPixels(
                RenderLayer(text, style, pixelWidth, pixelHeight, padding, mask: false, includeStroke: true, includeFill: false),
                pixelWidth,
                pixelHeight);
            var recipe = style.Recipe;
            if (recipe == GlyphMaterialRecipe.None)
            {
                // Defensive: a bare GlyphStyle built outside the style factory
                // still gets the policy recipe for its material and strength.
                recipe = GlyphMaterialPolicy.BuildRecipe(material, materialStrength);
            }

            pixels = ApplyMaterialFallback(
                pixels,
                fillCoverage,
                strokeOnly,
                style,
                text,
                recipe,
                pixelWidth,
                pixelHeight,
                dpi);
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
    /// Bakes the clean material fallback fill layer (ADR-0014) over the
    /// standard result. Only pixels the fill covers are rewritten: the outer
    /// stroke ring and the glow halo keep the standard pixels, so the halo is
    /// never clipped at the fill edge. Inside the fill the fallback fill is
    /// composited over the outer share of the outline
    /// (<c>stroke × (1 − fillCoverage)</c>), so the inner half of the outline
    /// can never show through the translucent fill, and then blended over the
    /// standard (post-glow) pixel in proportion to the strength: the glow's
    /// inner white-hot band gives way gradually instead of jumping the moment
    /// the strength leaves zero. The fallback look is deliberately clean:
    /// <list type="bullet">
    /// <item>Fill alpha is <c>coverage × (1 − recipe.Translucency)</c> only:
    /// a smooth opacity curve with no per-pixel noise and no pinholes.</item>
    /// <item>The haze layer lifts the tint toward white by
    /// <c>recipe.LuminosityOpacity</c> (more for frosted, less for acrylic).</item>
    /// <item>The clear-coat sheen lifts only top/left facing edges, driven by
    /// the positive coverage gradient (<c>recipe.SpecularHighlight</c>);
    /// bottom/right edges stay at the deep tint — there is no 360° rim and no
    /// dirty inner-rim darkening.</item>
    /// <item>Very light deterministic grain from <c>recipe.NoiseOpacity</c>
    /// perturbs only the colour channels, never the alpha.</item>
    /// </list>
    /// All channels stay premultiplied because every straight tint channel is
    /// clamped to 0–1 before being multiplied by the fill alpha.
    /// </summary>
    private static byte[] ApplyMaterialFallback(
        byte[] pixels,
        float[] fillCoverage,
        byte[] strokePixels,
        GlyphStyle style,
        string text,
        GlyphMaterialRecipe recipe,
        int width,
        int height,
        double dpi)
    {
        var strength = MaterialStrengthOf(style);

        var sigma = Math.Max(0.6, style.FontSize * FallbackHighlightSigmaFraction / SigmaExtent * dpi);
        var smoothed = GaussianBlur(fillCoverage, width, height, sigma);

        var seed = MaterialSeed(text, style);
        if (style.Material == GlyphMaterial.Frosted)
        {
            seed ^= FrostedSeedSalt;
        }

        var color = style.Color;
        var baseR = color.R / 255.0;
        var baseG = color.G / 255.0;
        var baseB = color.B / 255.0;

        var hazeMix = Math.Clamp(recipe.LuminosityOpacity * FallbackHazeWhiteMix, 0, 1);
        var sheenMix = Math.Clamp(recipe.SpecularHighlight * FallbackSheenWhiteMix, 0, 1);
        var grainAmplitude = recipe.NoiseOpacity * FallbackGrainScale;
        var fillOpacity = Math.Clamp(1 - recipe.Translucency, 0, 1);

        return CompositeMaterialFill(pixels, fillCoverage, strokePixels, strength, index =>
        {
            var coverage = fillCoverage[index];
            var x = index % width;
            var y = index / width;

            // Directional light from above (plus a weaker share from the
            // left): coverage rising downward marks a top-facing edge and
            // coverage rising to the right marks a left-facing edge. Bottom
            // and right edges and the interior yield a non-positive change and
            // therefore no highlight.
            var above = smoothed[Math.Max(0, y - 1) * width + x];
            var below = smoothed[Math.Min(height - 1, y + 1) * width + x];
            var leftward = smoothed[y * width + Math.Max(0, x - 1)];
            var rightward = smoothed[y * width + Math.Min(width - 1, x + 1)];
            var light = Math.Max(0, below - above)
                        + FallbackLeftLightShare * Math.Max(0, rightward - leftward);
            var highlight = SmoothStep(FallbackHighlightStart, FallbackHighlightFull, light);

            // Smooth opacity curve only: coverage times the recipe opacity.
            var alpha = Math.Clamp(fillOpacity * coverage, 0, 1);

            // Haze first, then the directional sheen on top of it.
            var whiteMix = hazeMix + (1 - hazeMix) * highlight * sheenMix;
            var grain = (HashToUnit(seed, x, y) * 2 - 1) * grainAmplitude;

            return new MaterialFill(
                alpha,
                Math.Clamp(baseR + (1 - baseR) * whiteMix + grain, 0, 1),
                Math.Clamp(baseG + (1 - baseG) * whiteMix + grain, 0, 1),
                Math.Clamp(baseB + (1 - baseB) * whiteMix + grain, 0, 1));
        });
    }

    /// <summary>
    /// One material fill pixel: the fill's alpha (0–1) and its straight,
    /// non-premultiplied tint channels (0–1).
    /// </summary>
    private readonly record struct MaterialFill(double Alpha, double TintR, double TintG, double TintB);

    /// <summary>
    /// Shared per-pixel compositor for the baked material fallback. Pixels outside the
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

    private readonly record struct Key(string Text, GlyphStyle Style, GlyphBitmapLayer Layer);

    private sealed record Entry(Key Key, GlyphBitmap Bitmap, long Bytes);
}
