using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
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
        if (style.GlowStrength <= 0)
        {
            return new GlyphBitmap(basePixels, pixelWidth, pixelHeight, pixelWidth / dpi, pixelHeight / dpi);
        }

        var maskLayer = RenderLayer(text, style, pixelWidth, pixelHeight, padding, mask: true, includeStroke: true);
        var coverage = ExtractCoverage(maskLayer, pixelWidth, pixelHeight);
        // The inner white-hot band hugs the fill edge, so it is measured from
        // a fill-only mask; the outline stroke stays outside the band.
        var fillMaskLayer = RenderLayer(text, style, pixelWidth, pixelHeight, padding, mask: true, includeStroke: false);
        var fillCoverage = ExtractCoverage(fillMaskLayer, pixelWidth, pixelHeight);
        var pixels = BakeGlow(basePixels, coverage, fillCoverage, style, pixelWidth, pixelHeight, dpi);
        return new GlyphBitmap(pixels, pixelWidth, pixelHeight, pixelWidth / dpi, pixelHeight / dpi);
    }

    private static RenderTargetBitmap RenderLayer(
        string text,
        GlyphStyle style,
        int pixelWidth,
        int pixelHeight,
        double padding,
        bool mask,
        bool includeStroke)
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

                var fill = new SolidColorBrush(style.Color);
                fill.Freeze();
                context.DrawGeometry(fill, null, geometry);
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
