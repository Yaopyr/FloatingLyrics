using System.Security.Cryptography;
using System.Windows;
using System.Windows.Media;
using FloatingLyrics.App.Overlay;
using FloatingLyrics.Core.Config;
using FloatingLyrics.Core.Materials;

namespace FloatingLyrics.App.Tests.Overlay;

/// <summary>
/// The baked material path (ADR-0014): Standard and zero strength keep the
/// pre-material baseline byte for byte, while Acrylic/Frosted resolve through
/// the material policy to the clean material fallback. The fallback fill is a
/// smooth tinted/matte translucent layer with a directional top/left
/// micro-highlight and very light RGB-only grain: no alpha noise or pinholes,
/// no 360° dirty rim, outer stroke/glow untouched, premultiplied and
/// deterministic. Acrylic and Frosted stay clearly distinct.
/// </summary>
public class GlyphMaterialCacheTests
{
    private const byte FillRed = 0x2E;
    private const byte FillGreen = 0x86;
    private const byte FillBlue = 0xC1;
    private static readonly Color FillColor = Color.FromRgb(FillRed, FillGreen, FillBlue);

    [StaTheory]
    [InlineData("A", "Segoe UI", 96.0, 0.6, 1.0, 0xFF, 0xFF, 0xFF, 2.0, "60846A5BBDAABEF64AA441652E74FFA5234B7C3AD708477487070FCCB867EA81")]
    [InlineData("A", "Segoe UI", 64.0, 0.0, 1.0, 0x2E, 0x86, 0xC1, 2.0, "2E56E08FF641E165CCC500BF2F06DF5432DC65F8C8F1E7928C3B9CAB71286E5B")]
    [InlineData("A", "Segoe UI", 64.0, 1.0, 1.5, 0x2E, 0x86, 0xC1, 2.0, "C21465239CC4D943A9642C4DC12D3137F50EEA53CE569637E30E74FEA87F3C30")]
    [InlineData("字", "Microsoft YaHei", 48.0, 1.0, 1.0, 0x2E, 0x86, 0xC1, 2.0, "964E517B1549706A7A0DB56981363A08FFB0E8E8E600728E10B374EB2DD26C92")]
    public void StandardAndZeroStrengthMaterial_MatchThePreMaterialBaseline(
        string text,
        string fontFamily,
        double fontSize,
        double glowStrength,
        double dpiScale,
        byte r,
        byte g,
        byte b,
        double outlineThickness,
        string expectedHash)
    {
        var color = Color.FromRgb(r, g, b);
        var style = new GlyphStyle(fontFamily, fontSize, FontWeights.Normal, color, Colors.Black, outlineThickness, glowStrength, dpiScale);

        // Standard material keeps the baseline.
        Assert.Equal(expectedHash, Hash(new GlyphBitmapCache().Get(text, style)));

        // Any material at zero strength resolves to Standard and keeps it too,
        // regardless of whether real glass would be available.
        foreach (var material in new[] { GlyphMaterial.Acrylic, GlyphMaterial.Frosted })
        {
            Assert.Equal(expectedHash, Hash(new GlyphBitmapCache().Get(text, Material(style, material, 0))));
            Assert.Equal(
                expectedHash,
                Hash(new GlyphBitmapCache().Get(text, Material(style, material, 0, GlyphMaterialCapabilities.GlassReady))));
        }

        // A Standard render mode never bakes material even if a stray positive
        // strength/recipe is carried alongside.
        var forcedStandard = style with
        {
            Material = GlyphMaterial.Acrylic,
            MaterialStrength = 0.8,
            RenderMode = GlyphRenderMode.Standard,
            Recipe = GlyphMaterialPolicy.BuildRecipe(GlyphMaterial.Acrylic, 0.8),
        };
        Assert.Equal(expectedHash, Hash(new GlyphBitmapCache().Get(text, forcedStandard)));
    }

    [StaTheory]
    [InlineData(GlyphMaterial.Acrylic)]
    [InlineData(GlyphMaterial.Frosted)]
    public void FallbackMaterial_DiffersFromStandard(GlyphMaterial material)
    {
        var standard = CreateStyle(0.8, 4);
        var fallback = Material(standard, material, 0.5);

        var standardBitmap = new GlyphBitmapCache().Get("A", standard);
        var fallbackBitmap = new GlyphBitmapCache().Get("A", fallback);

        Assert.Equal(GlyphRenderMode.MaterialFallback, fallback.RenderMode);
        Assert.Equal(standardBitmap.PixelWidth, fallbackBitmap.PixelWidth);
        Assert.Equal(standardBitmap.PixelHeight, fallbackBitmap.PixelHeight);
        Assert.Equal(standardBitmap.Pixels.Length, fallbackBitmap.Pixels.Length);
        Assert.NotEqual(standardBitmap.Pixels, fallbackBitmap.Pixels);
    }

    [StaFact]
    public void CacheKey_DistinguishesMaterialStrengthRenderModeAndLayer()
    {
        var cache = new GlyphBitmapCache();
        var standard = CreateStyle();
        var acrylicHalf = Material(standard, GlyphMaterial.Acrylic, 0.5);
        var acrylicStrong = Material(standard, GlyphMaterial.Acrylic, 0.8);
        var frostedHalf = Material(standard, GlyphMaterial.Frosted, 0.5);
        var frostedStrong = Material(standard, GlyphMaterial.Frosted, 0.8);
        var acrylicGlass = Material(standard, GlyphMaterial.Acrylic, 0.5, GlyphMaterialCapabilities.GlassReady);

        var a = cache.Get("A", standard);
        var b = cache.Get("A", acrylicHalf);
        var c = cache.Get("A", acrylicStrong);
        var d = cache.Get("A", frostedHalf);
        var e = cache.Get("A", frostedStrong);
        var g = cache.Get("A", acrylicGlass);

        // Material, strength and render mode each get their own entry.
        Assert.NotSame(a, b);
        Assert.NotSame(b, c);
        Assert.NotSame(a, d);
        Assert.NotSame(b, d);
        Assert.NotSame(d, e);
        Assert.NotSame(b, g);
        Assert.Equal(GlyphRenderMode.MaterialFallback, acrylicHalf.RenderMode);
        Assert.Equal(GlyphRenderMode.Glass, acrylicGlass.RenderMode);
        Assert.NotEqual(a.Pixels, b.Pixels);
        Assert.NotEqual(b.Pixels, c.Pixels);
        Assert.NotEqual(a.Pixels, d.Pixels);
        Assert.NotEqual(b.Pixels, d.Pixels);
        Assert.NotEqual(d.Pixels, e.Pixels);
        Assert.Equal(6 * (long)a.Pixels.Length, cache.EstimatedBytes);

        // A second lookup with the same key still hits the cache.
        Assert.Same(b, cache.Get("A", acrylicHalf));
        Assert.Same(d, cache.Get("A", frostedHalf));
        Assert.Same(g, cache.Get("A", acrylicGlass));

        // Layer type is part of the key: the glass layers bake their own
        // entries and never collide with the composite bake or each other.
        Assert.Same(a, cache.Get("A", standard, GlyphBitmapLayer.Composite));
        var maskA = cache.Get("A", standard, GlyphBitmapLayer.FillMask);
        var maskB = cache.Get("A", acrylicHalf, GlyphBitmapLayer.FillMask);
        var shellB = cache.Get("A", acrylicHalf, GlyphBitmapLayer.Shell);
        Assert.NotSame(a, maskA);
        Assert.NotSame(maskA, maskB);
        Assert.NotSame(maskB, shellB);
        Assert.NotSame(b, shellB);
        Assert.NotEqual(a.Pixels, maskA.Pixels);
        Assert.NotEqual(maskB.Pixels, shellB.Pixels);
        Assert.Same(maskB, cache.Get("A", acrylicHalf, GlyphBitmapLayer.FillMask));
        Assert.Same(shellB, cache.Get("A", acrylicHalf, GlyphBitmapLayer.Shell));
        Assert.Equal(9 * (long)a.Pixels.Length, cache.EstimatedBytes);
    }

    [StaTheory]
    [InlineData(GlyphMaterial.Acrylic)]
    [InlineData(GlyphMaterial.Frosted)]
    public void FallbackMaterial_IsDeterministicForTheSameTextAndStyle(GlyphMaterial material)
    {
        var style = Material(CreateStyle(0.6, 2), material, 0.7);

        var first = new GlyphBitmapCache().Get("A", style);
        var second = new GlyphBitmapCache().Get("A", style);

        Assert.Equal(first.Pixels, second.Pixels);
        Assert.Equal(first.Pixels, new GlyphBitmapCache().Get("A", style).Pixels);
    }

    [StaTheory]
    [InlineData(GlyphMaterial.Acrylic)]
    [InlineData(GlyphMaterial.Frosted)]
    public void FallbackMaterial_MeanFillAlpha_DropsAsStrengthRises_AndFullStrengthIsHighlyTransparent(GlyphMaterial material)
    {
        // No outline or glow so the fill is the only layer in the bitmap.
        var fillStyle = CreateStyle();
        var standard = new GlyphBitmapCache().Get("A", fillStyle);
        var interior = FullCoveragePixels(standard);
        Assert.NotEmpty(interior);

        double[] strengths = [0.25, 0.5, 0.75, 1.0];
        var means = new List<double>();
        foreach (var strength in strengths)
        {
            means.Add(MeanAlpha(new GlyphBitmapCache().Get("A", Material(fillStyle, material, strength)), interior));
        }

        for (var i = 1; i < means.Count; i++)
        {
            Assert.True(means[i] < means[i - 1], $"Expected mean fill alpha to drop as strength rises: {string.Join(", ", means)}");
        }

        // 100% is allowed to be highly transparent without any readability floor.
        Assert.True(means[^1] < 128, $"Expected a highly transparent fill at 100%, mean alpha was {means[^1]:F1}.");
        Assert.True(means[^1] > 0, "The fill must stay visible, not vanish.");
    }

    [StaTheory]
    [InlineData(GlyphMaterial.Acrylic, 0.3)]
    [InlineData(GlyphMaterial.Acrylic, 0.7)]
    [InlineData(GlyphMaterial.Acrylic, 1.0)]
    [InlineData(GlyphMaterial.Frosted, 0.3)]
    [InlineData(GlyphMaterial.Frosted, 0.7)]
    [InlineData(GlyphMaterial.Frosted, 1.0)]
    public void FallbackMaterial_KeepsEveryPixelPremultiplied(GlyphMaterial material, double strength)
    {
        var style = Material(CreateStyle(0.8, 2), material, strength);
        var bitmap = new GlyphBitmapCache().Get("A", style);

        for (var i = 0; i < bitmap.Pixels.Length; i += 4)
        {
            var b = bitmap.Pixels[i];
            var g = bitmap.Pixels[i + 1];
            var r = bitmap.Pixels[i + 2];
            var a = bitmap.Pixels[i + 3];
            Assert.True(r <= a && g <= a && b <= a, $"Pixel {i / 4} is not premultiplied: R={r} G={g} B={b} A={a}");
        }
    }

    [StaTheory]
    [InlineData(GlyphMaterial.Acrylic)]
    [InlineData(GlyphMaterial.Frosted)]
    public void FallbackMaterial_LeavesPixelsOutsideTheFillUnchanged(GlyphMaterial material)
    {
        // Thick outline so the outer stroke ring has pixels well away from the
        // fill edge, plus a visible glow halo.
        var standard = CreateStyle(0.8, 4);
        var fallback = Material(standard, material, 0.7);

        var standardBitmap = new GlyphBitmapCache().Get("A", standard);
        var fallbackBitmap = new GlyphBitmapCache().Get("A", fallback);
        Assert.Equal(standardBitmap.PixelWidth, fallbackBitmap.PixelWidth);
        Assert.Equal(standardBitmap.PixelHeight, fallbackBitmap.PixelHeight);

        var width = standardBitmap.PixelWidth;
        var height = standardBitmap.PixelHeight;
        var fill = new bool[width * height];
        for (var i = 0; i < fill.Length; i++)
        {
            var idx = i * 4;
            var alpha = standardBitmap.Pixels[idx + 3];
            var r = standardBitmap.Pixels[idx + 2];
            var g = standardBitmap.Pixels[idx + 1];
            var b = standardBitmap.Pixels[idx];
            // Opaque pixels that are not the black outline stroke belong to the fill.
            fill[i] = alpha == 255 && (r > 40 || g > 40 || b > 40);
        }

        Assert.Contains(fill, value => value);

        // Everything more than two pixels away from any fill pixel (anti-aliased
        // fill edge included) is outer stroke or halo and must stay identical.
        const int guard = 2;
        var changedOutside = 0;
        for (var y = 0; y < height; y++)
        {
            for (var x = 0; x < width; x++)
            {
                if (NearFill(fill, width, height, x, y, guard))
                {
                    continue;
                }

                var idx = (y * width + x) * 4;
                for (var c = 0; c < 4; c++)
                {
                    if (standardBitmap.Pixels[idx + c] != fallbackBitmap.Pixels[idx + c])
                    {
                        changedOutside++;
                        break;
                    }
                }
            }
        }

        Assert.Equal(0, changedOutside);
    }

    [StaTheory]
    [InlineData(GlyphMaterial.Acrylic)]
    [InlineData(GlyphMaterial.Frosted)]
    public void FallbackMaterial_DoesNotLetTheOutlineBleedThroughTheTranslucentFill(GlyphMaterial material)
    {
        // Pure red fill over a pure blue outline: any blue inside the fill can
        // only come from the inner half of the outline showing through.
        var style = new GlyphStyle(
            "Segoe UI",
            64,
            FontWeights.Normal,
            Color.FromRgb(0xFF, 0, 0),
            Color.FromRgb(0, 0, 0xFF),
            4,
            0,
            1);
        var standardBitmap = new GlyphBitmapCache().Get("A", style);
        var fallbackBitmap = new GlyphBitmapCache().Get("A", Material(style, material, 0.6));

        var deepFill = 0;
        var alphaSum = 0.0;
        for (var i = 0; i < standardBitmap.Pixels.Length / 4; i++)
        {
            var idx = i * 4;
            if (standardBitmap.Pixels[idx + 3] != 255 ||
                standardBitmap.Pixels[idx + 2] != 255 ||
                standardBitmap.Pixels[idx + 1] != 0 ||
                standardBitmap.Pixels[idx] != 0)
            {
                continue;
            }

            deepFill++;
            var a = fallbackBitmap.Pixels[idx + 3];
            var g = fallbackBitmap.Pixels[idx + 1];
            var b = fallbackBitmap.Pixels[idx];
            var r = fallbackBitmap.Pixels[idx + 2];
            alphaSum += a;

            // The red fill may only be lifted toward white (equal R/G/B share);
            // blue leading red would mean the blue outline is bleeding through.
            Assert.True(b <= r, $"Outline bled through at pixel {i}: R={r} G={g} B={b} A={a}");
            Assert.True(g <= r, $"Unexpected green at pixel {i}: R={r} G={g} B={b} A={a}");
        }

        Assert.True(deepFill > 0, "No opaque red fill pixels found in the standard bake.");
        Assert.True(alphaSum / deepFill < 220, $"Expected a translucent fill, mean alpha was {alphaSum / deepFill:F1}.");
    }

    [StaTheory]
    [InlineData(GlyphMaterial.Acrylic, 0.5)]
    [InlineData(GlyphMaterial.Acrylic, 1.0)]
    [InlineData(GlyphMaterial.Frosted, 0.5)]
    [InlineData(GlyphMaterial.Frosted, 1.0)]
    public void FallbackMaterial_AlphaComesOnlyFromTheSmoothOpacityCurve_WithNoNoiseOrPinholes(GlyphMaterial material, double strength)
    {
        var fillStyle = CreateStyle();
        var standard = new GlyphBitmapCache().Get("A", fillStyle);
        var bitmap = new GlyphBitmapCache().Get("A", Material(fillStyle, material, strength));

        var interior = FullCoveragePixels(standard);
        Assert.NotEmpty(interior);

        // Every full-coverage interior pixel shares exactly one alpha value:
        // the old per-pixel grain in alpha (and its pinholes) is gone.
        var alphas = interior.Select(index => bitmap.Pixels[index * 4 + 3]).Distinct().ToList();
        Assert.Single(alphas);
        Assert.True(alphas[0] > 0, "The fill must not contain fully transparent pinholes.");
    }

    [StaTheory]
    [InlineData(GlyphMaterial.Acrylic)]
    [InlineData(GlyphMaterial.Frosted)]
    public void FallbackMaterial_GrainIsVeryLightAndOnlyTouchesColour(GlyphMaterial material)
    {
        // Deep samples at least four pixels inside the stroke are far enough
        // from any edge that neither the haze nor the directional sheen moves
        // them; only the light grain remains.
        var fillStyle = CreateStyle(fontSize: 160);
        var standard = new GlyphBitmapCache().Get("H", fillStyle);
        var bitmap = new GlyphBitmapCache().Get("H", Material(fillStyle, material, 0.8));
        var interior = Classify(standard).Deep;
        Assert.True(interior.Count >= 50, $"Expected enough deep interior pixels, got {interior.Count}.");

        // Transparency stays single-valued across the deep interior.
        Assert.Single(interior.Select(index => bitmap.Pixels[index * 4 + 3]).Distinct());

        // The light grain does perturb the colour channels slightly...
        foreach (var channel in new[] { 0, 1, 2 })
        {
            var min = interior.Min(index => bitmap.Pixels[index * 4 + channel]);
            var max = interior.Max(index => bitmap.Pixels[index * 4 + channel]);
            Assert.True(max - min >= 1, $"Expected subtle grain in channel {channel}, range was {max - min}.");
            Assert.True(max - min <= 12, $"Grain must stay very light in channel {channel}, range was {max - min}.");
        }
    }

    [StaTheory]
    [InlineData(GlyphMaterial.Acrylic)]
    [InlineData(GlyphMaterial.Frosted)]
    public void FallbackMaterial_HighlightsOnlyTopAndLeftEdges_WithoutAnyDarkRim(GlyphMaterial material)
    {
        // Fill-only bake of a glyph with long straight vertical/horizontal
        // strokes so top, bottom, left, right and deep samples are well defined.
        var fillStyle = CreateStyle(fontSize: 120);
        var standard = new GlyphBitmapCache().Get("H", fillStyle);
        var bitmap = new GlyphBitmapCache().Get("H", Material(fillStyle, material, 0.8));

        var edges = Classify(standard);
        Assert.NotEmpty(edges.Top);
        Assert.NotEmpty(edges.Bottom);
        Assert.NotEmpty(edges.Left);
        Assert.NotEmpty(edges.Right);
        Assert.NotEmpty(edges.Deep);

        var deep = MeanRatio(bitmap, edges.Deep);
        var top = MeanRatio(bitmap, edges.Top);
        var left = MeanRatio(bitmap, edges.Left);
        var bottom = MeanRatio(bitmap, edges.Bottom);
        var right = MeanRatio(bitmap, edges.Right);

        // Directional light from the top (with a weaker share from the left):
        // only the top and left facing edges are lifted toward white.
        var topThreshold = material == GlyphMaterial.Acrylic ? 0.04 : 0.003;
        var leftThreshold = material == GlyphMaterial.Acrylic ? 0.02 : 0.001;
        Assert.True(top > deep + topThreshold, $"{material}: expected a top-edge highlight, top {top:F4} vs deep {deep:F4}.");
        Assert.True(left > deep + leftThreshold, $"{material}: expected a left-edge highlight, left {left:F4} vs deep {deep:F4}.");

        // No 360° halo/rim: the bottom and right edges keep the deep tint with
        // neither a highlight nor the old dirty inner-rim darkening.
        Assert.InRange(bottom, deep - 0.02, deep + 0.02);
        Assert.InRange(right, deep - 0.02, deep + 0.02);
    }

    [StaFact]
    public void AcrylicFallback_IsMoreTranslucentAndSheenier_ThanFrosted()
    {
        var fillStyle = CreateStyle(fontSize: 120);
        var standard = new GlyphBitmapCache().Get("H", fillStyle);
        var acrylic = new GlyphBitmapCache().Get("H", Material(fillStyle, GlyphMaterial.Acrylic, 0.8));
        var frosted = new GlyphBitmapCache().Get("H", Material(fillStyle, GlyphMaterial.Frosted, 0.8));

        Assert.NotEqual(acrylic.Pixels, frosted.Pixels);

        var interior = FullCoveragePixels(standard);
        var acrylicAlpha = MeanAlpha(acrylic, interior);
        var frostedAlpha = MeanAlpha(frosted, interior);
        Assert.True(
            acrylicAlpha < frostedAlpha - 5,
            $"Expected acrylic to be more translucent: acrylic {acrylicAlpha:F1}, frosted {frostedAlpha:F1}.");

        var edges = Classify(standard);
        var acrylicDeep = MeanRatio(acrylic, edges.Deep);
        var frostedDeep = MeanRatio(frosted, edges.Deep);
        Assert.True(
            frostedDeep > acrylicDeep + 0.02,
            $"Expected the frosted fill to be hazier (closer to white): frosted {frostedDeep:F4}, acrylic {acrylicDeep:F4}.");

        // Acrylic carries a clear-coat sheen on the top edge; frosted is matte
        // with almost no specular highlight.
        var acrylicSheen = MeanRatio(acrylic, edges.Top) - acrylicDeep;
        var frostedSheen = MeanRatio(frosted, edges.Top) - frostedDeep;
        Assert.True(acrylicSheen > 0.04, $"Expected a visible acrylic sheen, got {acrylicSheen:F4}.");
        Assert.True(acrylicSheen > frostedSheen * 3, $"Acrylic sheen {acrylicSheen:F4} should far exceed frosted sheen {frostedSheen:F4}.");
    }

    [StaTheory]
    [InlineData(GlyphMaterial.Acrylic)]
    [InlineData(GlyphMaterial.Frosted)]
    public void FallbackMaterial_DirectionalSheen_GrowsWithStrength(GlyphMaterial material)
    {
        var fillStyle = CreateStyle(fontSize: 160);
        var standard = new GlyphBitmapCache().Get("H", fillStyle);
        var edges = Classify(standard);
        Assert.NotEmpty(edges.Top);
        Assert.NotEmpty(edges.Deep);

        double[] strengths = [0.25, 0.5, 0.75, 1.0];
        var lifts = new List<double>();
        foreach (var strength in strengths)
        {
            var bitmap = new GlyphBitmapCache().Get("H", Material(fillStyle, material, strength));
            lifts.Add(MeanRatio(bitmap, edges.Top) - MeanRatio(bitmap, edges.Deep));
        }

        for (var index = 1; index < lifts.Count; index++)
        {
            Assert.True(
                lifts[index] > lifts[index - 1],
                $"Expected the directional sheen to grow monotonically with strength: {string.Join(", ", lifts.Select(value => value.ToString("F4")))}.");
        }
    }

    [StaTheory]
    [InlineData(GlyphMaterial.Acrylic)]
    [InlineData(GlyphMaterial.Frosted)]
    public void Material_AtLowStrength_StaysCloseToTheStandardBake(GlyphMaterial material)
    {
        // Glow on, so the standard bake carries the inner white-hot band in the
        // fill and the halo outside it. Leaving zero strength must not swap the
        // fill out all at once: at 1% the material is barely a tint.
        var standard = CreateStyle(0.9, 2);
        var standardBitmap = new GlyphBitmapCache().Get("A", standard);
        var tintedBitmap = new GlyphBitmapCache().Get("A", Material(standard, material, 0.01));

        var maxDelta = MaxChannelDelta(standardBitmap, tintedBitmap);
        Assert.True(maxDelta <= 4, $"strength 1% already jumped {maxDelta} levels away from the standard bake.");
    }

    [StaTheory]
    [InlineData(GlyphMaterial.Acrylic)]
    [InlineData(GlyphMaterial.Frosted)]
    public void Material_StrengthDimsTheWhiteHotBandGradually(GlyphMaterial material)
    {
        // The inner white-hot band belongs to the standard fill. As the material
        // takes over it must fade smoothly with strength: nearly intact at 1%
        // and weaker at every step, instead of vanishing the moment strength
        // becomes positive.
        var standard = CreateStyle(0.9, 2);
        var standardBitmap = new GlyphBitmapCache().Get("A", standard);
        var band = InnerBandPixels(standardBitmap);
        Assert.True(band.Count > 0, "Expected opaque fill pixels lifted by the white-hot band.");

        var standardMean = MeanRed(standardBitmap, band);
        double[] strengths = [0.01, 0.25, 0.5, 0.75, 1.0];
        var means = strengths
            .Select(strength => MeanRed(new GlyphBitmapCache().Get("A", Material(standard, material, strength)), band))
            .ToList();

        Assert.True(
            means[0] >= standardMean - 3,
            $"1% already dimmed the white-hot band: mean red {means[0]:F1} vs standard {standardMean:F1}.");
        for (var index = 1; index < means.Count; index++)
        {
            Assert.True(
                means[index] <= means[index - 1] + 0.5,
                $"Band brightness must not rise with strength: {string.Join(", ", means.Select(value => value.ToString("F1")))}.");
        }

        Assert.True(
            means[^1] < means[0] - 10,
            $"Expected the band to fade at full strength: {string.Join(", ", means.Select(value => value.ToString("F1")))}.");
    }

    [StaFact]
    public void GlassFillMask_IsWhiteCoverageOnly_WithTheCompositeDimensions()
    {
        var standard = CreateStyle(0.8, 4, 64);
        var glass = Material(standard, GlyphMaterial.Acrylic, 0.6, GlyphMaterialCapabilities.GlassReady);
        Assert.Equal(GlyphRenderMode.Glass, glass.RenderMode);

        var cache = new GlyphBitmapCache();
        var composite = cache.Get("A", standard);
        var mask = cache.Get("A", glass, GlyphBitmapLayer.FillMask);
        var shell = cache.Get("A", glass, GlyphBitmapLayer.Shell);

        // The layers share the composite geometry so overlays align pixel for pixel.
        foreach (var layer in new[] { mask, shell })
        {
            Assert.Equal(composite.PixelWidth, layer.PixelWidth);
            Assert.Equal(composite.PixelHeight, layer.PixelHeight);
            Assert.Equal(composite.Width, layer.Width, 9);
            Assert.Equal(composite.Height, layer.Height, 9);
        }

        var maskNonZero = 0;
        var compositeNonZero = 0;
        var opaqueInterior = 0;
        for (var index = 0; index < mask.Pixels.Length / 4; index++)
        {
            var offset = index * 4;
            var alpha = mask.Pixels[offset + 3];

            // White premultiplied: R = G = B = A, no colour at all.
            Assert.Equal(alpha, mask.Pixels[offset]);
            Assert.Equal(alpha, mask.Pixels[offset + 1]);
            Assert.Equal(alpha, mask.Pixels[offset + 2]);

            if (alpha > 0)
            {
                maskNonZero++;
                Assert.True(
                    composite.Pixels[offset + 3] > 0,
                    $"Mask pixel {index} is outside the ink of the standard bake.");
            }

            if (composite.Pixels[offset + 3] > 0)
            {
                compositeNonZero++;
            }

            if (alpha == 255)
            {
                opaqueInterior++;
                // Full mask coverage is the fill interior, never the outline stroke.
                Assert.True(
                    composite.Pixels[offset + 2] >= FillRed - 8,
                    $"Mask pixel {index} covers stroke colour R={composite.Pixels[offset + 2]}.");
            }
        }

        // The mask carries the fill only: no outline ring, no glow halo.
        Assert.True(opaqueInterior > 0, "Expected fully covered fill pixels.");
        Assert.True(maskNonZero > 0, "Expected fill coverage.");
        Assert.True(
            maskNonZero < compositeNonZero,
            $"The mask ({maskNonZero}) must not include outline or glow ({compositeNonZero}).");

        // Deterministic across caches.
        Assert.Equal(mask.Pixels, new GlyphBitmapCache().Get("A", glass, GlyphBitmapLayer.FillMask).Pixels);
    }

    [StaFact]
    public void GlassShell_KeepsOuterStrokeAndGlow_TintAndHighlight_ButNoOpaqueFill()
    {
        // Blue outline over a blue fill so the outer stroke ring is easy to
        // recognise; no glow yet so the outline dominates the outside.
        var standard = new GlyphStyle(
            "Segoe UI",
            120,
            FontWeights.Normal,
            FillColor,
            Color.FromRgb(0x00, 0x00, 0xFF),
            4,
            0.8,
            1);
        var glass = Material(standard, GlyphMaterial.Acrylic, 0.8, GlyphMaterialCapabilities.GlassReady);
        Assert.Equal(GlyphRenderMode.Glass, glass.RenderMode);

        var cache = new GlyphBitmapCache();
        var standardBitmap = cache.Get("H", standard);
        var mask = cache.Get("H", glass, GlyphBitmapLayer.FillMask);
        var shell = cache.Get("H", glass, GlyphBitmapLayer.Shell);

        var width = shell.PixelWidth;
        var height = shell.PixelHeight;
        Assert.Equal(standardBitmap.PixelWidth, width);
        Assert.Equal(standardBitmap.PixelHeight, height);

        var outerStroke = 0;
        var glowOutside = 0;
        for (var index = 0; index < width * height; index++)
        {
            var offset = index * 4;
            var b = shell.Pixels[offset];
            var g = shell.Pixels[offset + 1];
            var r = shell.Pixels[offset + 2];
            var a = shell.Pixels[offset + 3];

            // Premultiplied BGRA invariant.
            Assert.True(r <= a && g <= a && b <= a, $"Shell pixel {index} is not premultiplied: R={r} G={g} B={b} A={a}");

            // The outer half of the outline stroke survives at full strength.
            if (a == 255 && b > 200 && r < 40)
            {
                outerStroke++;
            }

            // Glow outside the fill follows the standard bake's halo.
            if (mask.Pixels[offset + 3] == 0 && standardBitmap.Pixels[offset + 3] > 0 && a > 0)
            {
                glowOutside++;
            }
        }

        Assert.True(outerStroke > 100, $"Expected the outer stroke ring in the shell, found {outerStroke} pixels.");
        Assert.True(glowOutside > 50, $"Expected the glow halo in the shell, found {glowOutside} pixels.");

        // The interior is tint + highlight only: far below opaque, never a fill.
        var edges = Classify(mask);
        Assert.NotEmpty(edges.Deep);
        var deepAlphas = edges.Deep.Select(index => (int)shell.Pixels[index * 4 + 3]).ToList();
        Assert.True(deepAlphas.Max() <= 150, $"Shell interior reached alpha {deepAlphas.Max()}, expected tint only.");
        Assert.True(deepAlphas.Average() > 10, "Expected a visible glass tint in the shell interior.");

        // The tint keeps the glyph hue (blue fill -> blue-dominant straight colour).
        foreach (var index in edges.Deep)
        {
            var offset = index * 4;
            var alpha = shell.Pixels[offset + 3];
            Assert.True(shell.Pixels[offset] * 1.0 / alpha > shell.Pixels[offset + 2] * 1.0 / alpha + 0.2, "Expected the glyph hue in the tint.");
        }

        // Directional clear-coat light: top and left edges are lifted well above
        // the deep tint; the bottom and right inner rims are never highlighted -
        // they only carry the subtle darker refraction line of the edge optics.
        var deep = MeanRatio(shell, edges.Deep);
        var top = MeanRatio(shell, edges.Top);
        var left = MeanRatio(shell, edges.Left);
        var bottom = MeanRatio(shell, edges.Bottom);
        var right = MeanRatio(shell, edges.Right);
        Assert.True(top > deep + 0.04, $"Expected a top-edge clear-coat highlight, top {top:F4} vs deep {deep:F4}.");
        Assert.True(left > deep + 0.02, $"Expected a left-edge clear-coat highlight, left {left:F4} vs deep {deep:F4}.");
        // The bottom/right inner rims carry only the subtle thickness shade and
        // the light cool dispersion fringe (which shifts chroma, so the grey
        // ratio may move slightly), never a directional highlight.
        Assert.True(bottom <= deep + 0.035 && bottom >= deep - 0.08, $"Expected a subtle shaded bottom inner rim, bottom {bottom:F4} vs deep {deep:F4}.");
        Assert.True(right <= deep + 0.035 && right >= deep - 0.08, $"Expected a subtle shaded right inner rim, right {right:F4} vs deep {deep:F4}.");
        Assert.True(top > right + 0.04, $"Expected the top clear-coat highlight to clearly exceed the bottom/right rim, top {top:F4} vs right {right:F4}.");

        // Deterministic across caches.
        Assert.Equal(shell.Pixels, new GlyphBitmapCache().Get("H", glass, GlyphBitmapLayer.Shell).Pixels);
    }

    [StaTheory]
    [InlineData(GlyphMaterial.Acrylic)]
    [InlineData(GlyphMaterial.Frosted)]
    public void GlassShell_TintGrowsWithStrength_AndAcrylicIsLighterThanFrosted(GlyphMaterial material)
    {
        var standard = CreateStyle(fontSize: 120);
        var mask = new GlyphBitmapCache().Get("H", Material(standard, material, 0.8, GlyphMaterialCapabilities.GlassReady), GlyphBitmapLayer.FillMask);
        var deep = Classify(mask).Deep;
        Assert.NotEmpty(deep);

        // From 50% up the opaque fill carry is at most 6.25% and fades out, so
        // the shell interior is the growing tint/haze film (the low-strength
        // carry is covered by GlassShell_LowStrengthCarriesTheOpaqueGlyphFill).
        double[] strengths = [0.5, 0.75, 1.0];
        var means = strengths
            .Select(strength =>
            {
                var style = Material(standard, material, strength, GlyphMaterialCapabilities.GlassReady);
                var shell = new GlyphBitmapCache().Get("H", style, GlyphBitmapLayer.Shell);
                return deep.Average(index => (double)shell.Pixels[index * 4 + 3]);
            })
            .ToList();
        for (var index = 1; index < means.Count; index++)
        {
            Assert.True(means[index] > means[index - 1], $"Expected the shell tint to grow with strength: {string.Join(", ", means)}");
        }

        var acrylic = Material(standard, GlyphMaterial.Acrylic, 0.8, GlyphMaterialCapabilities.GlassReady);
        var frosted = Material(standard, GlyphMaterial.Frosted, 0.8, GlyphMaterialCapabilities.GlassReady);
        var acrylicShell = new GlyphBitmapCache().Get("H", acrylic, GlyphBitmapLayer.Shell);
        var frostedShell = new GlyphBitmapCache().Get("H", frosted, GlyphBitmapLayer.Shell);
        Assert.NotEqual(acrylicShell.Pixels, frostedShell.Pixels);

        var acrylicDeep = MeanRatio(acrylicShell, deep);
        var frostedDeep = MeanRatio(frostedShell, deep);
        Assert.True(frostedDeep > acrylicDeep + 0.02, $"Expected frosted to be hazier: frosted {frostedDeep:F4}, acrylic {acrylicDeep:F4}");

        var acrylicSheen = MeanRatio(acrylicShell, Classify(mask).Top) - acrylicDeep;
        var frostedSheen = MeanRatio(frostedShell, Classify(mask).Top) - frostedDeep;
        Assert.True(acrylicSheen > 0.04, $"Expected a visible acrylic clear-coat, got {acrylicSheen:F4}.");
        Assert.True(acrylicSheen > frostedSheen * 3, $"Acrylic clear-coat {acrylicSheen:F4} should far exceed frosted {frostedSheen:F4}.");
    }

    [StaFact]
    public void GlassShell_LowStrengthCarriesTheOpaqueGlyphFill_AndRevealsTheBackdropGradually()
    {
        // 0% strength is the Standard opaque fill; just above zero the glass
        // glyph must stay close to it and only gradually give way to the
        // blurred host backdrop as strength rises.
        var standard = CreateStyle(fontSize: 120);
        var cache = new GlyphBitmapCache();
        var mask = cache.Get("H", Material(standard, GlyphMaterial.Acrylic, 0.25, GlyphMaterialCapabilities.GlassReady), GlyphBitmapLayer.FillMask);
        var deep = Classify(mask).Deep;
        Assert.NotEmpty(deep);

        Assert.Equal(1.0, GlyphBitmapCache.ShellFillCarry(0), 10);
        Assert.Equal(Math.Pow(0.5, 4), GlyphBitmapCache.ShellFillCarry(0.5), 10);
        Assert.Equal(0.0, GlyphBitmapCache.ShellFillCarry(1), 10);

        double[] strengths = [0.02, 0.1, 0.25, 0.5, 0.75, 1.0];
        var means = strengths
            .Select(strength =>
            {
                var style = Material(standard, GlyphMaterial.Acrylic, strength, GlyphMaterialCapabilities.GlassReady);
                var shell = cache.Get("H", style, GlyphBitmapLayer.Shell);
                foreach (var index in deep)
                {
                    var offset = index * 4;
                    var alpha = shell.Pixels[offset + 3];
                    Assert.True(
                        shell.Pixels[offset] <= alpha && shell.Pixels[offset + 1] <= alpha && shell.Pixels[offset + 2] <= alpha,
                        $"Shell pixel {index} is not premultiplied at strength {strength}.");
                }

                return deep.Average(index => (double)shell.Pixels[index * 4 + 3]);
            })
            .ToList();

        // Just above 0% the shell interior is nearly opaque and carries the
        // glyph fill colour (blue #2E86C1): a smooth continuation of Standard.
        Assert.True(means[0] > 225, $"Expected a nearly opaque carry just above 0%, got mean alpha {means[0]:F1}.");
        var nearZeroShell = cache.Get("H", Material(standard, GlyphMaterial.Acrylic, 0.02, GlyphMaterialCapabilities.GlassReady), GlyphBitmapLayer.Shell);
        foreach (var index in deep)
        {
            var offset = index * 4;
            var alpha = nearZeroShell.Pixels[offset + 3] / 255.0;
            Assert.InRange(Math.Abs(nearZeroShell.Pixels[offset + 2] / alpha / 255.0 - FillRed / 255.0), 0, 0.03);
            Assert.InRange(Math.Abs(nearZeroShell.Pixels[offset + 1] / alpha / 255.0 - FillGreen / 255.0), 0, 0.03);
            Assert.InRange(Math.Abs(nearZeroShell.Pixels[offset] / alpha / 255.0 - FillBlue / 255.0), 0, 0.03);
        }

        // The opaque carry decays with strength, so the blurred backdrop is
        // progressively revealed up to the tuned 50% glass look.
        Assert.True(means[0] > means[1], $"Expected the carry to fade from 2% to 10%: {means[0]:F1} vs {means[1]:F1}");
        Assert.True(means[1] > means[2], $"Expected the carry to fade from 10% to 25%: {means[1]:F1} vs {means[2]:F1}");
        Assert.True(means[2] > means[3], $"Expected the carry to fade from 25% to 50%: {means[2]:F1} vs {means[3]:F1}");

        // Above 50% the carry is gone and the tint/haze film grows again.
        Assert.True(means[4] > means[3], $"Expected the tint film to grow from 50% to 75%: {means[3]:F1} vs {means[4]:F1}");
        Assert.True(means[5] > means[4], $"Expected the tint film to grow from 75% to 100%: {means[4]:F1} vs {means[5]:F1}");
    }

    private readonly record struct ShellEdgeMetrics(
        double TopLuma,
        double BottomLuma,
        double BottomBlueMinusRed,
        double InnerBlueMinusRed);

    private static ShellEdgeMetrics MeasureShellEdges(GlyphBitmap shell, EdgeSamples edges, List<int> innerWarm) => new(
        TopLuma: MeanPremultipliedLuma(shell, edges.Top),
        BottomLuma: MeanPremultipliedLuma(shell, edges.Bottom),
        BottomBlueMinusRed: MeanBlueMinusRed(shell, edges.Bottom),
        InnerBlueMinusRed: MeanBlueMinusRed(shell, innerWarm));

    [StaFact]
    public void GlassShell_AcrylicHasEdgeRefractionAndChromaticDispersion_FrostedStaysMatte()
    {
        // Fill-only bake of "H" (no outline, no glow) so the inner edge rim is
        // the only thing on the fill boundary.
        var standard = CreateStyle(fontSize: 120);
        var cache = new GlyphBitmapCache();

        // Long straight top/bottom/left/right edges + deep interior + the rows
        // two and three pixels above the bottom boundary (the warm inner band).
        var geometry = Material(standard, GlyphMaterial.Acrylic, 1.0, GlyphMaterialCapabilities.GlassReady);
        var mask = cache.Get("H", geometry, GlyphBitmapLayer.FillMask);
        var edges = Classify(mask);
        Assert.NotEmpty(edges.Top);
        Assert.NotEmpty(edges.Bottom);
        Assert.NotEmpty(edges.Deep);
        var innerWarm = RowsAbove(edges.Bottom, mask, [2, 3]);
        Assert.True(innerWarm.Count > 30, $"Expected inner rim pixels above the bottom edge, got {innerWarm.Count}.");

        ShellEdgeMetrics Measure(GlyphMaterial material, double strength, bool refraction, bool dispersion)
        {
            var style = Material(standard, material, strength, GlyphMaterialCapabilities.GlassReady);
            style = style with
            {
                Recipe = style.Recipe with
                {
                    EdgeRefraction = refraction ? style.Recipe.EdgeRefraction : 0,
                    Dispersion = dispersion ? style.Recipe.Dispersion : 0,
                },
            };
            return MeasureShellEdges(cache.Get("H", style, GlyphBitmapLayer.Shell), edges, innerWarm);
        }

        // Acrylic 100%: full optics vs refraction-only vs no edge optics at all.
        var acrylicFull = Measure(GlyphMaterial.Acrylic, 1.0, refraction: true, dispersion: true);
        var acrylicNoDispersion = Measure(GlyphMaterial.Acrylic, 1.0, refraction: true, dispersion: false);
        var acrylicNoEdge = Measure(GlyphMaterial.Acrylic, 1.0, refraction: false, dispersion: false);

        // Edge refraction: the top/left facing inner rim gets brighter (white
        // light rim, extra coverage), the bottom/right facing rim darkens into
        // the thin refraction line (lower premultiplied luma).
        var acrylicRimLight = acrylicFull.TopLuma - acrylicNoEdge.TopLuma;
        var acrylicFarShade = acrylicNoDispersion.BottomLuma - acrylicNoEdge.BottomLuma;
        Assert.True(acrylicRimLight > 0.03, $"Expected a visible acrylic edge refraction rim on top/left, got {acrylicRimLight:F4}.");
        Assert.True(acrylicFarShade < -0.01, $"Expected the bottom/right rim to deepen into a refraction line, got {acrylicFarShade:F4}.");

        // Chromatic dispersion: cool outer fringe on the boundary row, warm
        // inner fringe in the rows just inside it.
        var acrylicOuterFringe = acrylicFull.BottomBlueMinusRed - acrylicNoDispersion.BottomBlueMinusRed;
        var acrylicInnerFringe = acrylicFull.InnerBlueMinusRed - acrylicNoDispersion.InnerBlueMinusRed;
        Assert.True(acrylicOuterFringe > 0.02, $"Expected a cool outer dispersion fringe on the rim, got {acrylicOuterFringe:F4}.");
        Assert.True(acrylicInnerFringe < -0.008, $"Expected a warm inner dispersion fringe just inside the rim, got {acrylicInnerFringe:F4}.");

        // Default 50% still shows both, and both grow toward 100%.
        var halfFull = Measure(GlyphMaterial.Acrylic, 0.5, refraction: true, dispersion: true);
        var halfNoDispersion = Measure(GlyphMaterial.Acrylic, 0.5, refraction: true, dispersion: false);
        var halfNoEdge = Measure(GlyphMaterial.Acrylic, 0.5, refraction: false, dispersion: false);
        var halfRimLight = halfFull.TopLuma - halfNoEdge.TopLuma;
        var halfOuterFringe = halfFull.BottomBlueMinusRed - halfNoDispersion.BottomBlueMinusRed;
        Assert.True(halfRimLight > 0.01, $"Expected the edge refraction rim to stay visible at 50%, got {halfRimLight:F4}.");
        Assert.True(halfOuterFringe > 0.008, $"Expected the dispersion fringe to stay visible at 50%, got {halfOuterFringe:F4}.");
        Assert.True(acrylicRimLight > halfRimLight * 1.1, $"Expected the refraction rim to grow with strength: {halfRimLight:F4} -> {acrylicRimLight:F4}.");
        Assert.True(acrylicOuterFringe > halfOuterFringe * 1.5, $"Expected the dispersion fringe to grow with strength: {halfOuterFringe:F4} -> {acrylicOuterFringe:F4}.");

        // Frosted 100%: matte and clean - almost no refraction rim and no
        // meaningful chromatic fringe.
        var frostedFull = Measure(GlyphMaterial.Frosted, 1.0, refraction: true, dispersion: true);
        var frostedNoDispersion = Measure(GlyphMaterial.Frosted, 1.0, refraction: true, dispersion: false);
        var frostedNoEdge = Measure(GlyphMaterial.Frosted, 1.0, refraction: false, dispersion: false);
        var frostedRimLight = frostedFull.TopLuma - frostedNoEdge.TopLuma;
        var frostedOuterFringe = frostedFull.BottomBlueMinusRed - frostedNoDispersion.BottomBlueMinusRed;
        Assert.True(frostedRimLight < 0.02, $"Frosted must not carry a meaningful refraction rim (got {frostedRimLight:F4}).");
        Assert.True(Math.Abs(frostedOuterFringe) < 0.008, $"Frosted must not carry a chromatic fringe (got {frostedOuterFringe:F4}).");
        Assert.True(acrylicRimLight > frostedRimLight * 4, $"Acrylic edge refraction ({acrylicRimLight:F4}) must far exceed frosted ({frostedRimLight:F4}).");
        Assert.True(acrylicOuterFringe > Math.Abs(frostedOuterFringe) * 3, $"Acrylic dispersion ({acrylicOuterFringe:F4}) must far exceed frosted ({frostedOuterFringe:F4}).");
    }

    [StaFact]
    public void GlassShell_GlowFollowsTheGlyphColour()
    {
        // Pure red fill with a strong glow and no outline: every halo pixel of
        // the shell must carry the red hue.
        var standard = new GlyphStyle(
            "Segoe UI",
            120,
            FontWeights.Normal,
            Color.FromRgb(0xFF, 0, 0),
            Colors.Black,
            0,
            0.9,
            1);
        var glass = Material(standard, GlyphMaterial.Acrylic, 0.7, GlyphMaterialCapabilities.GlassReady);
        var cache = new GlyphBitmapCache();
        var mask = cache.Get("H", glass, GlyphBitmapLayer.FillMask);
        var shell = cache.Get("H", glass, GlyphBitmapLayer.Shell);

        var haloPixels = 0;
        for (var index = 0; index < mask.Pixels.Length / 4; index++)
        {
            var offset = index * 4;
            var a = shell.Pixels[offset + 3];
            if (mask.Pixels[offset + 3] != 0 || a < 16 || a == 255)
            {
                continue;
            }

            haloPixels++;
            var alpha = (double)a;
            var b = shell.Pixels[offset] / alpha;
            var g = shell.Pixels[offset + 1] / alpha;
            var r = shell.Pixels[offset + 2] / alpha;
            Assert.True(r > g + 0.3 && r > b + 0.3, $"Halo pixel {index} lost the glyph hue: R={r:F2} G={g:F2} B={b:F2} A={a}");
        }

        Assert.True(haloPixels > 50, $"Expected glow pixels outside the fill, found {haloPixels}.");
    }

    /// <summary>Premultiplied luma sum (0–1) of one pixel: how much light the layer contributes.</summary>
    private static double PremultipliedLuma(GlyphBitmap bitmap, int index)
    {
        var offset = index * 4;
        return (bitmap.Pixels[offset] + bitmap.Pixels[offset + 1] + bitmap.Pixels[offset + 2]) / (3.0 * 255.0);
    }

    private static double MeanPremultipliedLuma(GlyphBitmap bitmap, List<int> pixels) =>
        pixels.Average(index => PremultipliedLuma(bitmap, index));

    /// <summary>Straight blue-minus-red of one premultiplied pixel (0 when transparent).</summary>
    private static double BlueMinusRed(GlyphBitmap bitmap, int index)
    {
        var offset = index * 4;
        var alpha = bitmap.Pixels[offset + 3];
        return alpha == 0 ? 0 : (bitmap.Pixels[offset] - bitmap.Pixels[offset + 2]) / (double)alpha;
    }

    private static double MeanBlueMinusRed(GlyphBitmap bitmap, List<int> pixels) =>
        pixels.Average(index => BlueMinusRed(bitmap, index));

    /// <summary>
    /// Full-coverage pixels <paramref name="rows"/> rows above the given bottom
    /// boundary pixels of a glyph's fill (the inner dispersion band).
    /// </summary>
    private static List<int> RowsAbove(List<int> bottom, GlyphBitmap mask, int[] rows)
    {
        var width = mask.PixelWidth;
        var result = new List<int>();
        foreach (var index in bottom)
        {
            foreach (var row in rows)
            {
                var above = index - row * width;
                if (above >= 0 && mask.Pixels[above * 4 + 3] == 255)
                {
                    result.Add(above);
                }
            }
        }

        return result;
    }

    private static GlyphStyle CreateStyle(double glowStrength = 0, double outlineThickness = 0, double fontSize = 64) =>
        new("Segoe UI", fontSize, FontWeights.Normal, FillColor, Colors.Black, outlineThickness, glowStrength, 1);

    private static GlyphStyle Material(
        GlyphStyle style,
        GlyphMaterial material,
        double strength,
        GlyphMaterialCapabilities? capabilities = null)
    {
        var resolution = GlyphMaterialPolicy.Resolve(material, strength, capabilities);
        return style with
        {
            Material = resolution.Material,
            MaterialStrength = resolution.Strength,
            RenderMode = resolution.RenderMode,
            Recipe = resolution.Recipe,
        };
    }

    private static int MaxChannelDelta(GlyphBitmap a, GlyphBitmap b)
    {
        Assert.Equal(a.Pixels.Length, b.Pixels.Length);
        var max = 0;
        for (var index = 0; index < a.Pixels.Length; index++)
        {
            max = Math.Max(max, Math.Abs(a.Pixels[index] - b.Pixels[index]));
        }

        return max;
    }

    /// <summary>
    /// Opaque fill pixels lifted by the glow's inner white-hot band: the fill is
    /// #2E86C1, so red well above 0x2E can only come from the band (the outline
    /// is black and halo pixels are never opaque).
    /// </summary>
    private static List<int> InnerBandPixels(GlyphBitmap standard)
    {
        var result = new List<int>();
        for (var index = 0; index < standard.Pixels.Length / 4; index++)
        {
            var offset = index * 4;
            if (standard.Pixels[offset + 3] >= 250 && standard.Pixels[offset + 2] >= FillRed + 16)
            {
                result.Add(index);
            }
        }

        return result;
    }

    private static double MeanRed(GlyphBitmap bitmap, List<int> pixels) =>
        pixels.Average(index => (double)bitmap.Pixels[index * 4 + 2]);

    private static string Hash(GlyphBitmap bitmap) => Convert.ToHexString(SHA256.HashData(bitmap.Pixels));

    private static List<int> FullCoveragePixels(GlyphBitmap standard)
    {
        var result = new List<int>();
        for (var index = 0; index < standard.Pixels.Length / 4; index++)
        {
            if (standard.Pixels[index * 4 + 3] == 255)
            {
                result.Add(index);
            }
        }

        return result;
    }

    private static double MeanAlpha(GlyphBitmap bitmap, List<int> pixels) =>
        pixels.Average(index => (double)bitmap.Pixels[index * 4 + 3]);

    /// <summary>Straight (alpha-normalised) brightness ratio 0–1 of a premultiplied pixel.</summary>
    private static double Ratio(GlyphBitmap bitmap, int index)
    {
        var offset = index * 4;
        var alpha = bitmap.Pixels[offset + 3];
        if (alpha == 0)
        {
            return 0;
        }

        var sum = bitmap.Pixels[offset] + bitmap.Pixels[offset + 1] + bitmap.Pixels[offset + 2];
        return sum / (3.0 * alpha);
    }

    private static double MeanRatio(GlyphBitmap bitmap, List<int> pixels) =>
        pixels.Average(index => Ratio(bitmap, index));

    private readonly record struct EdgeSamples(
        List<int> Top,
        List<int> Bottom,
        List<int> Left,
        List<int> Right,
        List<int> Deep);

    /// <summary>
    /// Classifies opaque fill pixels of a fill-only standard bake (glow and
    /// outline off) into top/bottom/left/right edge samples and deep interior
    /// samples at least four pixels away from any edge.
    /// </summary>
    private static EdgeSamples Classify(GlyphBitmap standard)
    {
        var width = standard.PixelWidth;
        var height = standard.PixelHeight;
        var fill = new bool[width * height];
        for (var i = 0; i < fill.Length; i++)
        {
            fill[i] = standard.Pixels[i * 4 + 3] == 255;
        }

        var top = new List<int>();
        var bottom = new List<int>();
        var left = new List<int>();
        var right = new List<int>();
        var deep = new List<int>();
        for (var y = 0; y < height; y++)
        {
            for (var x = 0; x < width; x++)
            {
                var index = y * width + x;
                if (!fill[index])
                {
                    continue;
                }

                var isTop = y == 0 || !fill[index - width];
                var isBottom = y == height - 1 || !fill[index + width];
                var isLeft = x == 0 || !fill[index - 1];
                var isRight = x == width - 1 || !fill[index + 1];

                if (isTop)
                {
                    top.Add(index);
                }

                if (isBottom)
                {
                    bottom.Add(index);
                }

                if (isLeft)
                {
                    left.Add(index);
                }

                if (isRight)
                {
                    right.Add(index);
                }

                if (!isTop && !isBottom && !isLeft && !isRight && IsDeep(fill, width, height, x, y, radius: 4))
                {
                    deep.Add(index);
                }
            }
        }

        return new EdgeSamples(top, bottom, left, right, deep);
    }

    private static bool IsDeep(bool[] fill, int width, int height, int x, int y, int radius)
    {
        for (var dy = -radius; dy <= radius; dy++)
        {
            for (var dx = -radius; dx <= radius; dx++)
            {
                var nx = x + dx;
                var ny = y + dy;
                if (nx < 0 || ny < 0 || nx >= width || ny >= height || !fill[ny * width + nx])
                {
                    return false;
                }
            }
        }

        return true;
    }

    private static bool NearFill(
        bool[] fill,
        int width,
        int height,
        int x,
        int y,
        int radius,
        bool invert = false)
    {
        for (var dy = -radius; dy <= radius; dy++)
        {
            for (var dx = -radius; dx <= radius; dx++)
            {
                var nx = x + dx;
                var ny = y + dy;
                if (nx < 0 || ny < 0 || nx >= width || ny >= height)
                {
                    continue;
                }

                if (fill[ny * width + nx] != invert)
                {
                    return true;
                }
            }
        }

        return false;
    }
}
