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
/// material fill. The <see cref="GlyphRenderMode.MaterialFallback"/> look is a
/// smooth tinted/matte translucent fill (alpha follows coverage times the
/// recipe opacity only — no per-pixel alpha noise and no pinholes), a
/// directional top/left micro-highlight from the coverage gradient (no 360°
/// rim, no dirty inner rim darkening) and very light deterministic grain that
/// only perturbs the colour channels. <see cref="GlyphRenderMode.Glass"/> is
/// rendered from two dedicated software layers instead of the composite bake
/// (ADR-0014): <see cref="GlyphBitmapLayer.FillMask"/> is the fill coverage
/// only (white premultiplied mask) and <see cref="GlyphBitmapLayer.Shell"/> is
/// the overlay with the outer stroke, glow, glass tint/haze, directional
/// clear-coat highlight, inner edge refraction, light chromatic dispersion and
/// colour-only grain; both share the composite geometry so overlays align
/// pixel for pixel. A Composite request for a Glass style still returns
/// the clean fallback bake as a defensive composite, but the glass render path
/// never draws it.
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

    // ---- Shared directional top/left light (fallback fill and glass shell) ----
    // Sigma of the coverage gradient that drives the directional light, as a
    // fraction of the font size (over the 3-sigma kernel extent).
    private const double HighlightSigmaFraction = 0.03;

    // Share of the left edge relative to the top edge: the light comes mostly
    // from above, with a weaker share from the left.
    private const double LeftLightShare = 0.55;

    // The positive coverage gradient maps onto the 0..1 light through this
    // smoothstep window; only top/left facing edges clear the start. The same
    // pair drives the shell's refraction rim facing (top/left near, bottom/right
    // far), so both optics measure facing with one threshold pair.
    private const double DirectionalStart = 0.08;
    private const double DirectionalFull = 0.55;

    // White mix scales for the haze/luminosity layer and the clear-coat sheen.
    // The clean material fill haze mix is shared with the glass dust snapshot,
    // which reuses the clean fallback fill as the representative fill under
    // the shell overlay; the sheen mix stays fallback-only.
    internal const double MaterialHazeWhiteMix = 0.45;
    private const double FallbackSheenWhiteMix = 0.55;

    // Straight-colour amplitude scale for the light grain (multiplied by the
    // recipe noise opacity); grain never touches alpha.
    private const double FallbackGrainScale = 0.6;

    // Salt folded into the grain seed so frosted grain differs from acrylic
    // grain for the same text and style.
    private const uint FrostedSeedSalt = 0x9E3779B9u;

    // ---- Glass software layers (ADR-0014, ticket #44) ----
    // The fill mask is the fill coverage only. The shell is the overlay that
    // sits above the real glass fill: the outer half of the outline stroke,
    // the glow halo, a semi-transparent glass tint of the glyph colour with a
    // top/left clear-coat highlight and very light grain. The shell never
    // carries an opaque fill; its interior stays well below opaque.

    // The tint alpha is a share of the recipe tint opacity so the overlay is a
    // light film on top of the glass fill (the fill itself is tinted by the
    // compositor/effect graph). Keeps the interior around 0.28 (acrylic) and
    // 0.49 (frosted) alpha at full strength.
    private const double ShellTintOpacityScale = 0.70;

    // White mix scales for the haze/luminosity layer and the clear-coat sheen.
    private const double ShellHazeWhiteMix = 0.45;
    private const double ShellSheenWhiteMix = 0.60;

    // Extra alpha the directional clear-coat adds on top of the tint, scaled
    // by the recipe specular highlight.
    private const double ShellSheenAlphaScale = 0.40;

    // Colour-only grain amplitude scale (multiplied by the recipe noise opacity).
    private const double ShellGrainScale = 0.6;

    // Salt so the shell grain never coincides with the fallback grain.
    private const uint ShellSeedSalt = 0x85EBCA6Bu;

    // ---- Glass fill carry (gradual material strength, ADR-0014) ----
    // 0% strength is the Standard opaque fill; as strength rises the fill must
    // gradually give way to the blurred host backdrop. The shell therefore
    // carries an opaque glyph-colour film beneath its tint/optics whose alpha
    // is (1 - strength)^ShellFillCarryPower: at 1-10% strength the glyph stays
    // close to the Standard opaque fill, the default 50% keeps only a 6.25%
    // carry (the tuned glass look is preserved) and by 100% the carry is gone,
    // leaving the blurred backdrop fully visible under the tint film.
    private const double ShellFillCarryPower = 4.0;

    /// <summary>
    /// Opaque glyph-colour share the glass shell carries beneath its tint and
    /// optics at a given normalised material strength: 1 at strength 0 (the
    /// fill is exactly Standard), decaying as (1 - strength)^4 so the blurred
    /// backdrop is revealed gradually and fully gone at 100%.
    /// </summary>
    internal static double ShellFillCarry(double strength)
    {
        var s = Math.Clamp(strength, 0, 1);
        return Math.Pow(1 - s, ShellFillCarryPower);
    }

    /// <summary>
    /// Directional top/left light at pixel (x, y) from the smoothed fill
    /// coverage: coverage rising downward marks a top-facing edge and coverage
    /// rising to the right marks a left-facing edge. <see cref="Lit"/> is the
    /// top/left facing amount (only the positive gradient counts, so bottom and
    /// right edges and the interior yield zero), <see cref="Far"/> is the
    /// opposite bottom/right facing amount and <see cref="Highlight"/> is
    /// <see cref="Lit"/> mapped through the shared smoothstep window. One
    /// helper keeps the fallback fill and the glass shell measuring light the
    /// same way.
    /// </summary>
    private readonly record struct DirectionalLight(double Lit, double Far, double Highlight);

    private static DirectionalLight MeasureDirectionalLight(float[] smoothed, int width, int height, int x, int y)
    {
        var above = smoothed[Math.Max(0, y - 1) * width + x];
        var below = smoothed[Math.Min(height - 1, y + 1) * width + x];
        var leftward = smoothed[y * width + Math.Max(0, x - 1)];
        var rightward = smoothed[y * width + Math.Min(width - 1, x + 1)];
        var downward = below - above;
        var rightwardDelta = rightward - leftward;
        var lit = Math.Max(0, downward) + LeftLightShare * Math.Max(0, rightwardDelta);
        var far = Math.Max(0, -downward) + LeftLightShare * Math.Max(0, -rightwardDelta);
        return new DirectionalLight(lit, far, SmoothStep(DirectionalStart, DirectionalFull, lit));
    }

    // ---- Glass edge optics (ADR-0014, ticket #46) ----
    // The shell carries every per-glyph optical layer above the real glass
    // fill: tint + haze (luminosity), the directional clear-coat highlight, a
    // subtle inner edge refraction rim and a very light chromatic dispersion
    // fringe at the fill boundary, plus colour-only grain. All of them are
    // baked from the fill coverage, so they follow every transform of the line
    // exactly like the tint and the desktop and the stage share the same pixels.

    // Sigma of the coverage erosion that yields the inner edge band, as a
    // fraction of the font size (over the 3-sigma kernel extent). A 64 px font
    // gives about 2 px sigma, so the rim hugs the fill boundary for 2-4 px.
    private const double ShellEdgeSigmaFraction = 0.09;

    // Gain mapping (coverage - eroded) onto the rim band 0..1: a straight edge
    // reaches 1 at the boundary pixel and fades to 0 about two sigma inside.
    private const double ShellEdgeBandGain = 2.2;

    // White mix of the refracting rim on the top/left facing inner edge and
    // the extra alpha it contributes, both scaled by recipe.EdgeRefraction.
    private const double ShellRefractionWhiteMix = 0.70;
    private const double ShellRefractionAlphaScale = 0.55;

    // How much the far (bottom/right) inner rim deepens the tint: a thin
    // darker refraction line that reads as slab thickness. Scaled by
    // recipe.EdgeRefraction; the rim never gets brighter on the far side.
    private const double ShellRefractionShadeScale = 0.30;

    // Chromatic dispersion fringe on the inner rim: alpha scale (multiplied by
    // recipe.Dispersion) and the cool (outer) / warm (inner) straight colours
    // of the spectral split. Very light: a couple of percent at default 50%.
    private const double ShellDispersionAlphaScale = 0.55;
    private const double ShellDispersionCoolR = 0.36;
    private const double ShellDispersionCoolG = 0.80;
    private const double ShellDispersionCoolB = 1.00;
    private const double ShellDispersionWarmR = 1.00;
    private const double ShellDispersionWarmG = 0.76;
    private const double ShellDispersionWarmB = 0.40;

    // Rim band thresholds of the spectral split: the cool fringe hugs the
    // boundary, the warm fringe sits just inside it.
    private const double ShellDispersionOuterStart = 0.55;
    private const double ShellDispersionOuterFull = 0.95;
    private const double ShellDispersionInnerStart = 0.20;
    private const double ShellDispersionInnerFull = 0.65;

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
    /// Gets the baked bitmap for one layer of a glyph.
    /// <see cref="GlyphBitmapLayer.Composite"/> is the complete standard or
    /// material-fallback glyph. <see cref="GlyphBitmapLayer.FillMask"/> is the
    /// white fill-coverage mask and <see cref="GlyphBitmapLayer.Shell"/> is the
    /// glass overlay layer; both use the exact geometry (padding, pixel size,
    /// DPI) of the composite bake for the same text and style, so overlays line
    /// up with the normal render pixel for pixel. The cache key includes the
    /// layer, material, strength, render mode and colour, so no two variants
    /// share an entry.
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
        var metrics = _measurer.Measure(text, style);
        var padding = ComputePadding(style);
        var widthDip = Math.Max(1, metrics.Width + padding * 2);
        var heightDip = Math.Max(1, metrics.Height + padding * 2);
        var dpi = Math.Max(0.1, style.DpiScale);
        var pixelWidth = Math.Max(1, (int)Math.Ceiling(widthDip * dpi));
        var pixelHeight = Math.Max(1, (int)Math.Ceiling(heightDip * dpi));

        // Every layer shares the same padding, pixel size and DPI, so a glass
        // overlay and its mask land on exactly the composite glyph geometry.
        return layer switch
        {
            GlyphBitmapLayer.FillMask => BakeFillMask(text, style, pixelWidth, pixelHeight, padding, dpi),
            GlyphBitmapLayer.Shell => BakeShell(text, style, pixelWidth, pixelHeight, padding, dpi),
            _ => BakeComposite(text, style, pixelWidth, pixelHeight, padding, dpi),
        };
    }

    /// <summary>
    /// Bakes the complete standard or material-fallback glyph. Glass styles
    /// still get the clean material fallback here as a defensive composite
    /// (the real glass render path uses <see cref="GlyphBitmapLayer.FillMask"/>
    /// and <see cref="GlyphBitmapLayer.Shell"/> instead).
    /// </summary>
    private GlyphBitmap BakeComposite(
        string text,
        GlyphStyle style,
        int pixelWidth,
        int pixelHeight,
        double padding,
        double dpi)
    {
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
        // overwritten the moment the strength leaves zero. A Glass style gets
        // the same fallback bake here only as a defensive composite; the glass
        // render path uses the FillMask and Shell layers instead.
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

    /// <summary>
    /// Bakes the glass fill mask: the fill geometry's coverage only, as
    /// premultiplied white (R = G = B = A = coverage). No glyph colour, no
    /// outline stroke, no glow and no material effect; the same padding, pixel
    /// size and DPI as the composite bake keep the mask aligned with every
    /// other glyph layer.
    /// </summary>
    private static GlyphBitmap BakeFillMask(
        string text,
        GlyphStyle style,
        int pixelWidth,
        int pixelHeight,
        double padding,
        double dpi)
    {
        var fillCoverage = ExtractCoverage(
            RenderLayer(text, style, pixelWidth, pixelHeight, padding, mask: true, includeStroke: false),
            pixelWidth,
            pixelHeight);
        var pixels = new byte[pixelWidth * pixelHeight * 4];
        for (var i = 0; i < fillCoverage.Length; i++)
        {
            var alpha = ToByte(Math.Clamp(fillCoverage[i], 0f, 1f));
            var index = i * 4;
            pixels[index] = alpha;
            pixels[index + 1] = alpha;
            pixels[index + 2] = alpha;
            pixels[index + 3] = alpha;
        }

        return new GlyphBitmap(pixels, pixelWidth, pixelHeight, pixelWidth / dpi, pixelHeight / dpi);
    }

    /// <summary>
    /// The recipe the glass shell uses: the resolved style recipe when present,
    /// otherwise the policy recipe for the style's material and strength. A
    /// Standard style carries the zero recipe and gets outline + glow only.
    /// </summary>
    private static GlyphMaterialRecipe ShellRecipe(GlyphStyle style)
    {
        if (style.Recipe != GlyphMaterialRecipe.None)
        {
            return style.Recipe;
        }

        var strength = MaterialStrengthOf(style);
        return style.Material is GlyphMaterial.Acrylic or GlyphMaterial.Frosted && strength > 0
            ? GlyphMaterialPolicy.BuildRecipe(style.Material, strength)
            : GlyphMaterialRecipe.None;
    }

    /// <summary>
    /// Bakes the glass overlay (shell) layer on the composite geometry. It
    /// carries everything that stays on top of the real glass fill:
    /// <list type="bullet">
    /// <item>The outer half of the outline stroke
    /// (<c>stroke × (1 − fillCoverage)</c>), so the inner half is carved out
    /// and never shows through the fill.</item>
    /// <item>The same glow halo as the standard bake (same contour mask and
    /// Gaussian kernels, same glyph-colour hue), kept out of the fill
    /// interior.</item>
    /// <item>A semi-transparent glass tint of the glyph colour at the recipe
    /// tint opacity, lifted toward white by the recipe luminosity, with a
    /// top/left directional clear-coat highlight from the coverage gradient
    /// (recipe specular highlight) and very light colour-only grain (recipe
    /// noise). The interior is tint + highlight only: never an opaque fill.</item>
    /// <item>Edge optics on the inner rim of the fill: a subtle refraction
    /// band (recipe edge refraction) that brightens the top/left facing rim
    /// toward white and deepens the bottom/right facing rim into a thin darker
    /// line, plus a very light chromatic dispersion fringe (recipe dispersion)
    /// that splits the rim into a cool outer and a warm inner band. Frosted has
    /// almost none of either, acrylic has a clear but subtle rim.</item>
    /// </list>
    /// Premultiplied throughout because every layer is combined in
    /// premultiplied form and each channel is clamped to alpha before
    /// rounding. Deterministic: no random source, grain is a hash of the text,
    /// style and pixel coordinates.
    /// </summary>
    private static GlyphBitmap BakeShell(
        string text,
        GlyphStyle style,
        int pixelWidth,
        int pixelHeight,
        double padding,
        double dpi)
    {
        var fillCoverage = ExtractCoverage(
            RenderLayer(text, style, pixelWidth, pixelHeight, padding, mask: true, includeStroke: false),
            pixelWidth,
            pixelHeight);
        var strokeOnly = CopyPixels(
            RenderLayer(text, style, pixelWidth, pixelHeight, padding, mask: false, includeStroke: true, includeFill: false),
            pixelWidth,
            pixelHeight);

        var glowStrength = Math.Clamp(style.GlowStrength, 0, 1);
        float[]? silhouette = null;
        float[]? hot = null;
        float[]? soft = null;
        if (glowStrength > 0)
        {
            // Identical contour mask and kernels to BakeGlow, so the halo
            // outside the glyph matches the standard bake.
            silhouette = ExtractCoverage(
                RenderLayer(text, style, pixelWidth, pixelHeight, padding, mask: true, includeStroke: true),
                pixelWidth,
                pixelHeight);
            var sqrtStrength = Math.Sqrt(glowStrength);
            var hotSigma = Math.Max(0.5, style.FontSize * HotRadiusFraction * sqrtStrength / SigmaExtent * dpi);
            var haloSigma = Math.Max(0.5, HaloRadius(style) / SigmaExtent * dpi);
            hot = GaussianBlur(silhouette, pixelWidth, pixelHeight, hotSigma);
            soft = GaussianBlur(silhouette, pixelWidth, pixelHeight, haloSigma);
        }

        // Directional clear-coat light from the same smoothed fill gradient as
        // the fallback: coverage rising downward is a top-facing edge, rising
        // to the right is a left-facing edge.
        var sigma = Math.Max(0.6, style.FontSize * HighlightSigmaFraction / SigmaExtent * dpi);
        var smoothed = GaussianBlur(fillCoverage, pixelWidth, pixelHeight, sigma);

        // Inner edge band: coverage minus its eroded version is positive only
        // inside the fill within about two sigma of the boundary.
        var edgeSigma = Math.Max(0.6, style.FontSize * ShellEdgeSigmaFraction / SigmaExtent * dpi);
        var eroded = GaussianBlur(fillCoverage, pixelWidth, pixelHeight, edgeSigma);

        var recipe = ShellRecipe(style);
        var strength = MaterialStrengthOf(style);
        var fillCarry = ShellFillCarry(strength);
        var color = style.Color;
        var colorR = color.R / 255.0;
        var colorG = color.G / 255.0;
        var colorB = color.B / 255.0;
        var rimR = (255 * RimWhiteMix + color.R * (1 - RimWhiteMix)) / 255.0;
        var rimG = (255 * RimWhiteMix + color.G * (1 - RimWhiteMix)) / 255.0;
        var rimB = (255 * RimWhiteMix + color.B * (1 - RimWhiteMix)) / 255.0;

        var hazeMix = Math.Clamp(recipe.LuminosityOpacity * ShellHazeWhiteMix, 0, 1);
        var sheenMix = Math.Clamp(recipe.SpecularHighlight * ShellSheenWhiteMix, 0, 1);
        var tintAlpha = Math.Clamp(recipe.TintOpacity * ShellTintOpacityScale, 0, 1);
        var sheenAlpha = Math.Clamp(recipe.SpecularHighlight * ShellSheenAlphaScale, 0, 1);
        var grainAmplitude = recipe.NoiseOpacity * ShellGrainScale;
        var refraction = Math.Clamp(recipe.EdgeRefraction, 0, 1);
        var dispersion = Math.Clamp(recipe.Dispersion, 0, 1);
        var seed = MaterialSeed(text, style) ^ ShellSeedSalt;

        // Straight colours of the refracting rim (tint pulled toward white) and
        // of the two dispersion bands.
        var edgeWhiteR = colorR + (1 - colorR) * ShellRefractionWhiteMix;
        var edgeWhiteG = colorG + (1 - colorG) * ShellRefractionWhiteMix;
        var edgeWhiteB = colorB + (1 - colorB) * ShellRefractionWhiteMix;

        var pixels = new byte[pixelWidth * pixelHeight * 4];
        for (var i = 0; i < fillCoverage.Length; i++)
        {
            var coverage = Math.Clamp(fillCoverage[i], 0f, 1f);
            var outside = 1 - coverage;
            var index = i * 4;

            // Base layer: the outer half of the outline stroke plus the glow
            // halo, both outside the fill so the translucent fill stays clean.
            var baseB = strokeOnly[index] / 255.0 * outside;
            var baseG = strokeOnly[index + 1] / 255.0 * outside;
            var baseR = strokeOnly[index + 2] / 255.0 * outside;
            var baseA = strokeOnly[index + 3] / 255.0 * outside;

            if (silhouette is not null && silhouette[i] <= 0.5f)
            {
                var rim = glowStrength * RimShare * hot![i];
                var halo = glowStrength * HaloShare * soft![i];
                baseB += Math.Clamp(rim * rimB + halo * colorB, 0, 1) * outside;
                baseG += Math.Clamp(rim * rimG + halo * colorG, 0, 1) * outside;
                baseR += Math.Clamp(rim * rimR + halo * colorR, 0, 1) * outside;
                baseA += Math.Clamp(rim + halo, 0, 1) * outside;
            }

            // Keep the premultiplied invariant while clamping the accumulated
            // base layer.
            baseA = Math.Clamp(baseA, 0, 1);
            baseB = Math.Min(Math.Clamp(baseB, 0, 1), baseA);
            baseG = Math.Min(Math.Clamp(baseG, 0, 1), baseA);
            baseR = Math.Min(Math.Clamp(baseR, 0, 1), baseA);

            // Glass overlay: semi-transparent tint + directional clear-coat +
            // edge optics, built premultiplied in (filmA, filmR/G/B).
            double filmA = 0;
            double filmB = 0;
            double filmG = 0;
            double filmR = 0;
            if (coverage > 0)
            {
                var x = i % pixelWidth;
                var y = i / pixelWidth;
                var directional = MeasureDirectionalLight(smoothed, pixelWidth, pixelHeight, x, y);
                var light = directional.Lit;
                var far = directional.Far;
                var highlight = directional.Highlight;

                // Film: tint at the recipe opacity plus the directional sheen.
                filmA = Math.Clamp(coverage * (tintAlpha + highlight * sheenAlpha), 0, 1);
                var whiteMix = Math.Clamp(hazeMix + (1 - hazeMix) * highlight * sheenMix, 0, 1);
                var grain = (HashToUnit(seed, x, y) * 2 - 1) * grainAmplitude;
                var straightR = Math.Clamp(colorR + (1 - colorR) * whiteMix + grain, 0, 1);
                var straightG = Math.Clamp(colorG + (1 - colorG) * whiteMix + grain, 0, 1);
                var straightB = Math.Clamp(colorB + (1 - colorB) * whiteMix + grain, 0, 1);
                filmB = filmA * straightB;
                filmG = filmA * straightG;
                filmR = filmA * straightR;

                // Edge optics only on the inner rim band of the fill. Order:
                // far-side thickness shading first, then the chromatic
                // dispersion split, then the top/left refraction light on top
                // so the light-facing rim stays bright.
                var edge = Math.Clamp((coverage - eroded[i]) * ShellEdgeBandGain, 0, 1);
                if (edge > 0 && (refraction > 0 || dispersion > 0))
                {
                    if (refraction > 0)
                    {
                        // The bottom/right facing inner edge deepens into a thin
                        // darker line (slab thickness), never brighter.
                        var farFacing = SmoothStep(DirectionalStart, DirectionalFull, far);
                        var shade = Math.Clamp(edge * farFacing * refraction * ShellRefractionShadeScale, 0, 1);
                        if (shade > 0)
                        {
                            var keep = 1 - shade;
                            filmB *= keep;
                            filmG *= keep;
                            filmR *= keep;
                        }
                    }

                    if (dispersion > 0)
                    {
                        // Chromatic dispersion: cool fringe hugging the boundary,
                        // warm fringe just inside it, both very light.
                        var outer = SmoothStep(ShellDispersionOuterStart, ShellDispersionOuterFull, edge);
                        var inner = SmoothStep(ShellDispersionInnerStart, ShellDispersionInnerFull, edge) * (1 - outer);
                        var dispAlpha = dispersion * ShellDispersionAlphaScale * edge;
                        if (outer > 0)
                        {
                            var a = Math.Clamp(dispAlpha * outer, 0, 1);
                            var tail = 1 - a;
                            filmB = a * ShellDispersionCoolB + filmB * tail;
                            filmG = a * ShellDispersionCoolG + filmG * tail;
                            filmR = a * ShellDispersionCoolR + filmR * tail;
                            filmA = a + filmA * tail;
                        }

                        if (inner > 0)
                        {
                            var a = Math.Clamp(dispAlpha * inner, 0, 1);
                            var tail = 1 - a;
                            filmB = a * ShellDispersionWarmB + filmB * tail;
                            filmG = a * ShellDispersionWarmG + filmG * tail;
                            filmR = a * ShellDispersionWarmR + filmR * tail;
                            filmA = a + filmA * tail;
                        }
                    }

                    if (refraction > 0)
                    {
                        // The top/left facing inner edge catches the light and
                        // brightens toward white (refracting rim).
                        var near = SmoothStep(DirectionalStart, DirectionalFull, light);
                        var rimAlpha = Math.Clamp(edge * near * refraction * ShellRefractionAlphaScale, 0, 1);
                        if (rimAlpha > 0)
                        {
                            var tail = 1 - rimAlpha;
                            filmB = rimAlpha * edgeWhiteB + filmB * tail;
                            filmG = rimAlpha * edgeWhiteG + filmG * tail;
                            filmR = rimAlpha * edgeWhiteR + filmR * tail;
                            filmA = rimAlpha + filmA * tail;
                        }
                    }
                }

                // Gradual strength: the opaque glyph-colour fill carry sits
                // beneath the tint/optics film, so 1-10% strength stays close to
                // the Standard opaque fill and the blurred host backdrop is
                // revealed as the carry decays toward 0 at 100%.
                if (fillCarry > 0)
                {
                    var carryAlpha = Math.Clamp(coverage * fillCarry, 0, 1);
                    var carryRemain = 1 - filmA;
                    filmB += colorB * carryAlpha * carryRemain;
                    filmG += colorG * carryAlpha * carryRemain;
                    filmR += colorR * carryAlpha * carryRemain;
                    filmA += carryAlpha * carryRemain;
                }
            }

            // Tint overlay over the base layer, both premultiplied.
            var remain = 1 - filmA;
            var outA = filmA + baseA * remain;
            pixels[index] = ToByte(Math.Clamp(filmB + baseB * remain, 0, outA));
            pixels[index + 1] = ToByte(Math.Clamp(filmG + baseG * remain, 0, outA));
            pixels[index + 2] = ToByte(Math.Clamp(filmR + baseR * remain, 0, outA));
            pixels[index + 3] = ToByte(outA);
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

        var sigma = Math.Max(0.6, style.FontSize * HighlightSigmaFraction / SigmaExtent * dpi);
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

        var hazeMix = Math.Clamp(recipe.LuminosityOpacity * MaterialHazeWhiteMix, 0, 1);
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
            var highlight = MeasureDirectionalLight(smoothed, width, height, x, y).Highlight;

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
