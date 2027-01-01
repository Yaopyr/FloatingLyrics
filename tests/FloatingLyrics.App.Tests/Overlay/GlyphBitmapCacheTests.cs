using System.Security.Cryptography;
using System.Windows;
using System.Windows.Media;
using FloatingLyrics.App.Overlay;
using FloatingLyrics.Core.Config;

namespace FloatingLyrics.App.Tests.Overlay;

/// <summary>
/// Locks down the byte-budgeted LRU: entries are charged
/// <c>PixelWidth * PixelHeight * 4</c>, hits cost nothing, and eviction runs
/// until the estimate fits. Baking uses <see cref="System.Windows.Media.Imaging.RenderTargetBitmap"/>,
/// so the tests run on an STA thread.
/// </summary>
public class GlyphBitmapCacheTests
{
    private const long OneMegabyte = 1024 * 1024;

    [Fact]
    public void DefaultBudget_IsFourMegabytes()
    {
        Assert.Equal(4 * OneMegabyte, new GlyphBitmapCache().BudgetBytes);
    }

    [StaFact]
    public void SameKey_SamePixels_AcrossBudgets()
    {
        var style = CreateStyle();
        var a = new GlyphBitmapCache(4 * OneMegabyte).Get("A", style);
        var b = new GlyphBitmapCache(8 * OneMegabyte).Get("A", style);
        Assert.Equal(a.Pixels, b.Pixels);
    }

    [StaFact]
    public void ByteBudget_EvictsOldestEntriesUntilTheEstimateFits()
    {
        const long budget = OneMegabyte;
        var cache = new GlyphBitmapCache(budget);
        var style = CreateStyle();

        for (var i = 0; i < 100; i++)
        {
            var bitmap = cache.Get($"G{i:D3}", style);
            Assert.True(bitmap.PixelWidth > 0);
            Assert.True(bitmap.PixelHeight > 0);
        }

        Assert.InRange(cache.EstimatedBytes, 1, budget);

        // One 128px-class glyph is tens of kilobytes, so 100 distinct keys
        // cannot all fit in 1MB: the LRU must have evicted the early ones.
        Assert.True(
            cache.EstimatedBytes <= budget,
            $"Expected the estimate to stay within {budget} bytes, was {cache.EstimatedBytes}.");
    }

    [StaFact]
    public void Get_ReturnsRawPremultipliedPixels()
    {
        var cache = new GlyphBitmapCache();
        var style = CreateStyle();

        var bitmap = cache.Get("A", style);

        Assert.Equal(bitmap.PixelWidth * bitmap.PixelHeight * 4, bitmap.Pixels.Length);
        Assert.True(bitmap.Width > 0);
        Assert.True(bitmap.Height > 0);
        Assert.Contains(bitmap.Pixels.Where((_, index) => index % 4 == 3), alpha => alpha > 0);
    }

    [StaFact]
    public void SameKeyHit_DoesNotAddEstimatedBytes()
    {
        var cache = new GlyphBitmapCache();
        var style = CreateStyle();

        var first = cache.Get("AB", style);
        var estimated = cache.EstimatedBytes;

        Assert.Equal((long)first.PixelWidth * first.PixelHeight * 4, estimated);

        var second = cache.Get("AB", style);

        Assert.Same(first, second);
        Assert.Equal(estimated, cache.EstimatedBytes);
    }

    [StaFact]
    public void Clear_ResetsEstimatedBytesToZeroAndKeepsWorking()
    {
        var cache = new GlyphBitmapCache();
        var style = CreateStyle();
        cache.Get("A", style);
        cache.Get("B", style);
        Assert.True(cache.EstimatedBytes > 0);

        cache.Clear();

        Assert.Equal(0, cache.EstimatedBytes);

        var reloaded = cache.Get("A", style);
        Assert.Equal((long)reloaded.PixelWidth * reloaded.PixelHeight * 4, cache.EstimatedBytes);
    }

    [StaFact]
    public void EntryLargerThanTheBudget_IsNotRetained()
    {
        var cache = new GlyphBitmapCache(16);
        var style = CreateStyle();

        var bitmap = cache.Get("A", style);

        Assert.True(bitmap.PixelWidth > 0);
        Assert.Equal(0, cache.EstimatedBytes);
    }

    [StaFact]
    public void Lru_EvictsTheLeastRecentlyUsedEntry()
    {
        // Same glyph with different colours keeps every entry the same size but
        // gives distinct cache keys, so the byte budget maps to an entry count.
        var red = CreateStyle() with { Color = Colors.Red };
        var green = CreateStyle() with { Color = Colors.Green };
        var blue = CreateStyle() with { Color = Colors.Blue };
        var yellow = CreateStyle() with { Color = Colors.Yellow };

        var probe = new GlyphBitmapCache(long.MaxValue);
        probe.Get("A", red);
        var entryBytes = probe.EstimatedBytes;
        Assert.True(entryBytes > 0);

        var cache = new GlyphBitmapCache(entryBytes * 3);
        var a = cache.Get("A", red);
        var b = cache.Get("A", green);
        var c = cache.Get("A", blue);
        Assert.Equal(entryBytes * 3, cache.EstimatedBytes);

        // Touch A so B becomes the least recently used entry.
        Assert.Same(a, cache.Get("A", red));

        var d = cache.Get("A", yellow);
        Assert.Equal(entryBytes * 3, cache.EstimatedBytes);

        // A, C and D survived; B was evicted and is baked again.
        Assert.Same(a, cache.Get("A", red));
        Assert.Same(c, cache.Get("A", blue));
        Assert.Same(d, cache.Get("A", yellow));
        Assert.Equal(entryBytes * 3, cache.EstimatedBytes);
        Assert.NotSame(b, cache.Get("A", green));
    }

    [StaTheory]
    [InlineData(1.25)]
    [InlineData(1.5)]
    public void Width_EqualsPixelWidthOverDpiScale(double dpiScale)
    {
        var cache = new GlyphBitmapCache();
        var style = CreateStyle() with { DpiScale = dpiScale };

        var bitmap = cache.Get("字", style);

        Assert.Equal(bitmap.PixelWidth / dpiScale, bitmap.Width, 6);
        Assert.Equal(bitmap.PixelHeight / dpiScale, bitmap.Height, 6);
    }

    [StaFact]
    public void GlowStrength_Zero_LeavesNoPixelsOutsideTheGlyph()
    {
        var cache = new GlyphBitmapCache();
        var bitmap = cache.Get("A", CreateStyle(0, Colors.White, outlineThickness: 2));

        // The one-pixel frame around the baked glyph must stay free of glow
        // when the glow is off; only outline anti-aliasing fringe may remain.
        for (var x = 0; x < bitmap.PixelWidth; x++)
        {
            Assert.True(AlphaAt(bitmap, x, 0) <= 16, $"top x={x}");
            Assert.True(AlphaAt(bitmap, x, bitmap.PixelHeight - 1) <= 16, $"bottom x={x}");
        }

        for (var y = 0; y < bitmap.PixelHeight; y++)
        {
            Assert.True(AlphaAt(bitmap, 0, y) <= 16, $"left y={y}");
            Assert.True(AlphaAt(bitmap, bitmap.PixelWidth - 1, y) <= 16, $"right y={y}");
        }
    }

    [StaTheory]
    [InlineData("#FF0000")] // Red: red channel dominates the halo.
    [InlineData("#0057FF")] // Blue: blue channel dominates the halo.
    public void GlowStrength_Positive_BakesOuterHaloInTheGlyphHue(string hex)
    {
        var color = (Color)ColorConverter.ConvertFromString(hex)!;
        var ink = new GlyphBitmapCache().Get("A", CreateStyle(0, color));
        var inkBounds = OpaqueBounds(ink);

        var bitmap = new GlyphBitmapCache().Get("A", CreateStyle(1, color));
        var outside = OutsidePixels(bitmap, inkBounds)
            .Where(pixel => pixel.A >= 32 && pixel.R + pixel.G + pixel.B > 0)
            .ToList();

        Assert.NotEmpty(outside);
        foreach (var pixel in outside)
        {
            // BGRA: the halo keeps the glyph hue, so the glyph's dominant
            // channel leads the other two in the faint premultiplied fringe.
            Assert.True(
                (pixel.R >= pixel.G && pixel.R >= pixel.B && pixel.R > 0) ||
                (pixel.B >= pixel.G && pixel.B >= pixel.R && pixel.B > 0),
                $"R={pixel.R} G={pixel.G} B={pixel.B}");
        }
    }

    [StaFact]
    public void GlowStrength_Higher_ExpandsTheHaloFartherOutAndMakesItBrighter()
    {
        var low = new GlyphBitmapCache().Get("A", CreateStyle(0.25, Colors.Red, outlineThickness: 0));
        var high = new GlyphBitmapCache().Get("A", CreateStyle(1, Colors.Red, outlineThickness: 0));

        // Farther: the opaque bounds expand with strength.
        var lowBounds = OpaqueBounds(low);
        var highBounds = OpaqueBounds(high);
        Assert.True(highBounds.MaxX - highBounds.MinX > lowBounds.MaxX - lowBounds.MinX);
        Assert.True(highBounds.MaxY - highBounds.MinY > lowBounds.MaxY - lowBounds.MinY);

        // Brighter: on halo pixels that carry a glow in both bakes, the mean
        // alpha and colour brightness are higher at full strength than at
        // quarter (the glow scales with strength per pixel).
        var stats = CompareOuterHalo(low, high);
        Assert.True(stats.HighMeanAlpha > stats.LowMeanAlpha);
        Assert.True(stats.HighMeanBrightness > stats.LowMeanBrightness);
    }

    [StaTheory]
    [InlineData(28)]
    [InlineData(56)]
    public void HaloRadius_IsFortyFivePercentOfFontSizeAtFullStrength(double fontSize)
    {
        Assert.Equal(fontSize * 0.45, GlyphBitmapCache.HaloRadius(CreateStyle(1, Colors.White, fontSize: fontSize)), 6);
    }

    [StaFact]
    public void HaloRadius_AtHalfStrength_IsAboutThirtyPercentOfFontSize()
    {
        // Radius scales with sqrt(strength): 0.45*sqrt(0.5) ≈ 0.318, matching
        // the documented ~30% visible radius at the default 50% strength.
        var radius = GlyphBitmapCache.HaloRadius(CreateStyle(0.5, Colors.White, fontSize: 28));
        Assert.InRange(radius / 28.0, 0.28, 0.33);
        Assert.Equal(28 * 0.45 * Math.Sqrt(0.5), radius, 6);
    }

    [StaFact]
    public void HaloRadius_IsZeroWhenGlowIsOff()
    {
        Assert.Equal(0, GlyphBitmapCache.HaloRadius(CreateStyle(0, Colors.White, fontSize: 28)), 6);
    }

    [StaFact]
    public void HaloRadius_ScalesProportionallyWithFontSize()
    {
        Assert.Equal(28 * 0.45, GlyphBitmapCache.HaloRadius(CreateStyle(1, Colors.White, fontSize: 28)), 6);

        var small = GlyphBitmapCache.HaloRadius(CreateStyle(1, Colors.White, fontSize: 28));
        var large = GlyphBitmapCache.HaloRadius(CreateStyle(1, Colors.White, fontSize: 56));
        Assert.Equal(large, small * 2, 6);
    }

    [StaFact]
    public void GlowPadding_GrowsTheBitmapDimensions()
    {
        var off = new GlyphBitmapCache().Get("A", CreateStyle(0, Colors.White, outlineThickness: 0));
        var on = new GlyphBitmapCache().Get("A", CreateStyle(1, Colors.White, outlineThickness: 0));

        Assert.True(on.PixelWidth > off.PixelWidth);
        Assert.True(on.PixelHeight > off.PixelHeight);
    }

    [StaFact]
    public void HaloAlpha_DecaysContinuouslyAwayFromTheGlyph()
    {
        var bitmap = new GlyphBitmapCache().Get("A", CreateStyle(1, Colors.Red));
        var bounds = OpaqueBounds(bitmap);

        // Walk the center row outward toward the right edge; the halo alpha
        // must not climb back up toward the bitmap border.
        var y = (bounds.MinY + bounds.MaxY) / 2;
        var previous = 255;
        for (var x = bounds.MaxX + 1; x < bitmap.PixelWidth; x++)
        {
            var alpha = AlphaAt(bitmap, x, y);
            Assert.True(alpha <= previous + 1, $"alpha climbed at x={x}: {previous} -> {alpha}");
            previous = alpha;
        }
    }

    [StaFact]
    public void HaloTail_StaysFaintAtTheBitmapBorder()
    {
        var bitmap = new GlyphBitmapCache().Get("A", CreateStyle(1, Colors.Red, outlineThickness: 0));

        for (var x = 0; x < bitmap.PixelWidth; x++)
        {
            Assert.True(AlphaAt(bitmap, x, 0) <= 24, $"top x={x}");
            Assert.True(AlphaAt(bitmap, x, bitmap.PixelHeight - 1) <= 24, $"bottom x={x}");
        }

        for (var y = 0; y < bitmap.PixelHeight; y++)
        {
            Assert.True(AlphaAt(bitmap, 0, y) <= 24, $"left y={y}");
            Assert.True(AlphaAt(bitmap, bitmap.PixelWidth - 1, y) <= 24, $"right y={y}");
        }
    }

    [StaFact]
    public void WhiteHotCore_BrightensTheInnerEdgeBandTowardWhite()
    {
        // Green glyph #66FFB2: the inner edge band lifts the fill red channel
        // above the pure glyph red (102); the soft halo keeps the hue.
        var color = Color.FromRgb(0x66, 0xFF, 0xB2);
        var bitmap = new GlyphBitmapCache().Get("A", CreateStyle(1, color));

        var interior = new List<(byte B, byte G, byte R, byte A)>();
        for (var y = 0; y < bitmap.PixelHeight; y++)
        {
            for (var x = 0; x < bitmap.PixelWidth; x++)
            {
                var idx = (y * bitmap.PixelWidth + x) * 4;
                var alpha = bitmap.Pixels[idx + 3];
                if (alpha >= 32)
                {
                    interior.Add((bitmap.Pixels[idx], bitmap.Pixels[idx + 1], bitmap.Pixels[idx + 2], alpha));
                }
            }
        }

        Assert.NotEmpty(interior);
        Assert.True(interior.Max(pixel => pixel.R) > 102);
    }

    [StaFact]
    public void WhiteHotCore_LeavesDeepInteriorAtTheOriginalFillColor()
    {
        // Saturated fill #2E86C1: only the narrow inner-edge band may move
        // toward white; pixels deep in the glyph keep the original fill colour
        // instead of being washed out as a whole.
        var color = Color.FromRgb(0x2E, 0x86, 0xC1);
        var bitmap = new GlyphBitmapCache().Get("A", CreateStyle(1, color, outlineThickness: 2));

        var kept = 0;
        for (var y = 0; y < bitmap.PixelHeight; y++)
        {
            for (var x = 0; x < bitmap.PixelWidth; x++)
            {
                var idx = (y * bitmap.PixelWidth + x) * 4;
                if (bitmap.Pixels[idx + 3] < 200)
                {
                    continue;
                }

                var r = bitmap.Pixels[idx + 2];
                var g = bitmap.Pixels[idx + 1];
                var b = bitmap.Pixels[idx];
                // The black outline stroke keeps its own colour; skip it.
                if (r < 20 && g < 20 && b < 20)
                {
                    continue;
                }

                if (Math.Abs(r - color.R) <= 14 &&
                    Math.Abs(g - color.G) <= 14 &&
                    Math.Abs(b - color.B) <= 14)
                {
                    kept++;
                }
            }
        }

        Assert.True(kept > 0, "deep interior was washed toward white");
    }

    [StaFact]
    public void WhiteHotCore_BrightensDarkFill_WhileKeepingOutlineStrokeDark()
    {
        // Dark fill #333333 with a black outline: the interior fill must still
        // be lifted toward white, while the black outline stroke stays untouched.
        var color = Color.FromRgb(0x33, 0x33, 0x33);
        var bitmap = new GlyphBitmapCache().Get("A", CreateStyle(1, color, outlineThickness: 2));

        var fillChannels = new List<byte>();
        var hasOutlineStroke = false;
        for (var y = 0; y < bitmap.PixelHeight; y++)
        {
            for (var x = 0; x < bitmap.PixelWidth; x++)
            {
                var idx = (y * bitmap.PixelWidth + x) * 4;
                var alpha = bitmap.Pixels[idx + 3];
                if (alpha < 200)
                {
                    continue;
                }

                var r = bitmap.Pixels[idx + 2];
                var g = bitmap.Pixels[idx + 1];
                var b = bitmap.Pixels[idx];
                if (r < 20 && g < 20 && b < 20)
                {
                    hasOutlineStroke = true;
                }
                else
                {
                    fillChannels.Add(r);
                }
            }
        }

        Assert.NotEmpty(fillChannels);
        Assert.True(fillChannels.Max() > 0x33, $"dark fill was not brightened: max R={fillChannels.Max()}");
        Assert.True(hasOutlineStroke, "black outline stroke was not preserved");
    }

    private static GlyphStyle CreateStyle() => new(
        "Segoe UI",
        96,
        FontWeights.Normal,
        Colors.White,
        Colors.Black,
        2,
        0.6,
        1);

    private static GlyphStyle CreateStyle(double strength, Color color, double fontSize = 64, double outlineThickness = 2) =>
        new("Segoe UI", fontSize, FontWeights.Normal, color, Colors.Black, outlineThickness, strength, 1);

    private static GlyphStyle Acrylic(GlyphStyle style, double strength) =>
        style with { Material = GlyphMaterial.Acrylic, MaterialStrength = strength };

    private static GlyphStyle Frosted(GlyphStyle style, double strength) =>
        style with { Material = GlyphMaterial.Frosted, MaterialStrength = strength };

    private static GlyphStyle WithMaterial(GlyphStyle style, GlyphMaterial material, double strength) =>
        style with { Material = material, MaterialStrength = strength };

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
            if (standard.Pixels[offset + 3] >= 250 && standard.Pixels[offset + 2] >= 0x2E + 16)
            {
                result.Add(index);
            }
        }

        return result;
    }

    private static double MeanRed(GlyphBitmap bitmap, List<int> pixels) =>
        pixels.Average(index => (double)bitmap.Pixels[index * 4 + 2]);

    private static string Hash(GlyphBitmap bitmap) => Convert.ToHexString(SHA256.HashData(bitmap.Pixels));

    /// <summary>
    /// Pre-material bake hashes captured from the shipped baseline before the
    /// material work landed; Standard and zero-strength acrylic must keep them
    /// byte for byte.
    /// </summary>
    [StaTheory]
    [InlineData("A", "Segoe UI", 96.0, 0.6, 1.0, 0xFF, 0xFF, 0xFF, 2.0, "60846A5BBDAABEF64AA441652E74FFA5234B7C3AD708477487070FCCB867EA81")]
    [InlineData("A", "Segoe UI", 64.0, 0.0, 1.0, 0x2E, 0x86, 0xC1, 2.0, "2E56E08FF641E165CCC500BF2F06DF5432DC65F8C8F1E7928C3B9CAB71286E5B")]
    [InlineData("A", "Segoe UI", 64.0, 1.0, 1.5, 0x2E, 0x86, 0xC1, 2.0, "C21465239CC4D943A9642C4DC12D3137F50EEA53CE569637E30E74FEA87F3C30")]
    [InlineData("字", "Microsoft YaHei", 48.0, 1.0, 1.0, 0x2E, 0x86, 0xC1, 2.0, "964E517B1549706A7A0DB56981363A08FFB0E8E8E600728E10B374EB2DD26C92")]
    public void StandardAndZeroStrengthAcrylic_MatchThePreMaterialBaseline(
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

        Assert.Equal(expectedHash, Hash(new GlyphBitmapCache().Get(text, style)));

        var zeroStrength = Acrylic(style, 0);

        Assert.Equal(expectedHash, Hash(new GlyphBitmapCache().Get(text, zeroStrength)));
    }

    [StaFact]
    public void Acrylic_DiffersFromStandard()
    {
        var standard = CreateStyle();
        var acrylic = Acrylic(standard, 0.5);

        var standardBitmap = new GlyphBitmapCache().Get("A", standard);
        var acrylicBitmap = new GlyphBitmapCache().Get("A", acrylic);

        Assert.Equal(standardBitmap.Pixels.Length, acrylicBitmap.Pixels.Length);
        Assert.NotEqual(standardBitmap.Pixels, acrylicBitmap.Pixels);
    }

    [StaFact]
    public void CacheKey_DistinguishesMaterialAndStrength()
    {
        var cache = new GlyphBitmapCache();
        var standard = CreateStyle();
        var acrylicHalf = Acrylic(standard, 0.5);
        var acrylicStrong = Acrylic(standard, 0.8);
        var frostedHalf = Frosted(standard, 0.5);
        var frostedStrong = Frosted(standard, 0.8);

        var a = cache.Get("A", standard);
        var b = cache.Get("A", acrylicHalf);
        var c = cache.Get("A", acrylicStrong);
        var d = cache.Get("A", frostedHalf);
        var e = cache.Get("A", frostedStrong);

        Assert.NotSame(a, b);
        Assert.NotSame(b, c);
        Assert.NotSame(a, d);
        Assert.NotSame(b, d);
        Assert.NotSame(d, e);
        Assert.NotEqual(a.Pixels, b.Pixels);
        Assert.NotEqual(b.Pixels, c.Pixels);
        Assert.NotEqual(a.Pixels, d.Pixels);
        Assert.NotEqual(b.Pixels, d.Pixels);
        Assert.NotEqual(d.Pixels, e.Pixels);

        // A second lookup with the same key still hits the cache.
        Assert.Same(b, cache.Get("A", acrylicHalf));
        Assert.Same(d, cache.Get("A", frostedHalf));
        Assert.Equal((long)a.Pixels.Length * 5, cache.EstimatedBytes);
    }

    [StaFact]
    public void Acrylic_IsDeterministicForTheSameTextAndStyle()
    {
        var style = Acrylic(CreateStyle(), 0.7);

        var first = new GlyphBitmapCache().Get("A", style);
        var second = new GlyphBitmapCache().Get("A", style);

        Assert.Equal(first.Pixels, second.Pixels);
        Assert.Equal(first.Pixels, new GlyphBitmapCache().Get("A", style).Pixels);
    }

    [StaFact]
    public void Acrylic_MeanFillAlpha_DecreasesAsStrengthRises()
    {
        // No outline or glow so the fill is the only layer in the bitmap.
        var fillStyle = CreateStyle(0, Color.FromRgb(0x2E, 0x86, 0xC1), fontSize: 64, outlineThickness: 0);
        var standard = new GlyphBitmapCache().Get("A", fillStyle);
        var interior = new List<int>();
        for (var i = 0; i < standard.Pixels.Length / 4; i++)
        {
            if (standard.Pixels[i * 4 + 3] > 250)
            {
                interior.Add(i);
            }
        }

        Assert.NotEmpty(interior);

        double[] strengths = [0.25, 0.5, 0.75, 1.0];
        var means = new List<double>();
        foreach (var strength in strengths)
        {
            var bitmap = new GlyphBitmapCache().Get("A", Acrylic(fillStyle, strength));
            var sum = 0.0;
            foreach (var pixel in interior)
            {
                sum += bitmap.Pixels[pixel * 4 + 3];
            }

            means.Add(sum / interior.Count);
        }

        for (var i = 1; i < means.Count; i++)
        {
            Assert.True(
                means[i] < means[i - 1],
                $"Expected mean fill alpha to drop as strength rises: {string.Join(", ", means)}");
        }

        // 100% is allowed to be highly transparent without any readability floor.
        Assert.True(means[^1] < 128, $"Expected highly transparent core at 100%, mean alpha was {means[^1]:F1}.");
    }

    [StaTheory]
    [InlineData(0.3)]
    [InlineData(0.7)]
    [InlineData(1.0)]
    public void Acrylic_KeepsEveryPixelPremultiplied(double strength)
    {
        var style = Acrylic(CreateStyle(0.8, Color.FromRgb(0x2E, 0x86, 0xC1), fontSize: 64, outlineThickness: 2), strength);
        var bitmap = new GlyphBitmapCache().Get("A", style);

        for (var i = 0; i < bitmap.Pixels.Length; i += 4)
        {
            var b = bitmap.Pixels[i];
            var g = bitmap.Pixels[i + 1];
            var r = bitmap.Pixels[i + 2];
            var a = bitmap.Pixels[i + 3];
            Assert.True(
                r <= a && g <= a && b <= a,
                $"Pixel {i / 4} is not premultiplied: R={r} G={g} B={b} A={a}");
        }
    }

    [StaFact]
    public void Acrylic_LeavesPixelsOutsideTheFillUnchanged()
    {
        // Thick outline so the outer stroke ring has pixels well away from the
        // fill edge, plus a visible glow halo.
        var standard = CreateStyle(0.8, Color.FromRgb(0x2E, 0x86, 0xC1), fontSize: 64, outlineThickness: 4);
        var acrylic = Acrylic(standard, 0.7);

        var standardBitmap = new GlyphBitmapCache().Get("A", standard);
        var acrylicBitmap = new GlyphBitmapCache().Get("A", acrylic);
        Assert.Equal(standardBitmap.PixelWidth, acrylicBitmap.PixelWidth);
        Assert.Equal(standardBitmap.PixelHeight, acrylicBitmap.PixelHeight);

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
                    if (standardBitmap.Pixels[idx + c] != acrylicBitmap.Pixels[idx + c])
                    {
                        changedOutside++;
                        break;
                    }
                }
            }
        }

        Assert.Equal(0, changedOutside);
    }

    [StaFact]
    public void Acrylic_DoesNotLetTheOutlineBleedThroughTheTranslucentFill()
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
        var acrylicBitmap = new GlyphBitmapCache().Get("A", Acrylic(style, 0.6));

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
            var a = acrylicBitmap.Pixels[idx + 3];
            var g = acrylicBitmap.Pixels[idx + 1];
            var b = acrylicBitmap.Pixels[idx];
            var r = acrylicBitmap.Pixels[idx + 2];
            alphaSum += a;

            // The red fill may only be lifted toward white (equal R/G/B share);
            // blue leading red would mean the blue outline is bleeding through.
            Assert.True(b <= r, $"Outline bled through at pixel {i}: R={r} G={g} B={b} A={a}");
            Assert.True(g <= r, $"Unexpected green at pixel {i}: R={r} G={g} B={b} A={a}");
        }

        Assert.True(deepFill > 0, "No opaque red fill pixels found in the standard bake.");
        Assert.True(alphaSum / deepFill < 220, $"Expected a translucent fill, mean alpha was {alphaSum / deepFill:F1}.");
    }

    [StaFact]
    public void Acrylic_AddsGrainToTheDeepInterior()
    {
        var fillStyle = CreateStyle(0, Color.FromRgb(0x2E, 0x86, 0xC1), fontSize: 64, outlineThickness: 0);
        var standard = new GlyphBitmapCache().Get("A", fillStyle);
        var acrylic = new GlyphBitmapCache().Get("A", Acrylic(fillStyle, 0.8));

        var alphas = new HashSet<byte>();
        for (var i = 0; i < standard.Pixels.Length / 4; i++)
        {
            if (standard.Pixels[i * 4 + 3] == 255)
            {
                alphas.Add(acrylic.Pixels[i * 4 + 3]);
            }
        }

        Assert.True(alphas.Count > 3, $"Expected frost grain in the fill, saw {alphas.Count} distinct alpha values.");
    }

    [StaFact]
    public void Acrylic_EdgeBandIsHighlightedAndOuterRimDarkened()
    {
        var fillStyle = CreateStyle(0, Color.FromRgb(0x2E, 0x86, 0xC1), fontSize: 64, outlineThickness: 0);
        var standard = new GlyphBitmapCache().Get("A", fillStyle);
        var acrylic = new GlyphBitmapCache().Get("A", Acrylic(fillStyle, 0.8));

        var width = standard.PixelWidth;
        var height = standard.PixelHeight;
        var fill = new bool[width * height];
        for (var i = 0; i < fill.Length; i++)
        {
            fill[i] = standard.Pixels[i * 4 + 3] == 255;
        }

        double Ratio(int index)
        {
            var idx = index * 4;
            var a = acrylic.Pixels[idx + 3];
            if (a == 0)
            {
                return 0;
            }

            return (acrylic.Pixels[idx] + acrylic.Pixels[idx + 1] + acrylic.Pixels[idx + 2]) / (double)a;
        }

        var deep = new List<double>();
        var boundary = new List<double>();
        var allFill = new List<double>();
        for (var y = 1; y < height - 1; y++)
        {
            for (var x = 1; x < width - 1; x++)
            {
                var index = y * width + x;
                if (!fill[index])
                {
                    continue;
                }

                allFill.Add(Ratio(index));
                var touchesOutside =
                    !fill[index - 1] || !fill[index + 1] || !fill[index - width] || !fill[index + width];
                if (touchesOutside)
                {
                    boundary.Add(Ratio(index));
                    continue;
                }

                if (NearFill(fill, width, height, x, y, 1, invert: true))
                {
                    // Next to a non-fill pixel: part of the edge band.
                    continue;
                }

                deep.Add(Ratio(index));
            }
        }

        Assert.NotEmpty(deep);
        Assert.NotEmpty(boundary);
        var deepMean = deep.Average();

        // The inner edge band lifts the fill toward white somewhere along the
        // contour; the deep interior keeps the plain tinted colour.
        Assert.True(allFill.Max() > deepMean * 1.08, $"No inner-edge highlight found: max {allFill.Max():F2}, deep mean {deepMean:F2}.");

        // The outermost fill pixels carry the dark matte rim, so on average they
        // are darker (relative to alpha) than the deep interior.
        Assert.True(
            boundary.Average() < deepMean,
            $"Expected the outer rim to be darker than the interior: rim {boundary.Average():F2}, deep {deepMean:F2}.");
    }

    [StaTheory]
    [InlineData(GlyphMaterial.Acrylic)]
    [InlineData(GlyphMaterial.Frosted)]
    public void Material_AtLowStrength_StaysCloseToTheStandardBake(GlyphMaterial material)
    {
        // Glow on, so the standard bake carries the inner white-hot band in the
        // fill and the halo outside it. Leaving zero strength must not swap the
        // fill out all at once: at 1% the material is barely a tint.
        var standard = CreateStyle(0.9, Color.FromRgb(0x2E, 0x86, 0xC1), fontSize: 64, outlineThickness: 2);
        var standardBitmap = new GlyphBitmapCache().Get("A", standard);
        var tintedBitmap = new GlyphBitmapCache().Get("A", WithMaterial(standard, material, 0.01));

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
        var standard = CreateStyle(0.9, Color.FromRgb(0x2E, 0x86, 0xC1), fontSize: 64, outlineThickness: 2);
        var standardBitmap = new GlyphBitmapCache().Get("A", standard);
        var band = InnerBandPixels(standardBitmap);
        Assert.True(band.Count > 0, "Expected opaque fill pixels lifted by the white-hot band.");

        var standardMean = MeanRed(standardBitmap, band);
        double[] strengths = [0.01, 0.25, 0.5, 0.75, 1.0];
        var means = new List<double>();
        foreach (var strength in strengths)
        {
            var bitmap = new GlyphBitmapCache().Get("A", WithMaterial(standard, material, strength));
            means.Add(MeanRed(bitmap, band));
        }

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
    public void Frosted_DiffersFromStandardAndAcrylicAtTheSameStrength()
    {
        var standard = CreateStyle();
        var acrylic = Acrylic(standard, 0.5);
        var frosted = Frosted(standard, 0.5);

        var standardBitmap = new GlyphBitmapCache().Get("A", standard);
        var acrylicBitmap = new GlyphBitmapCache().Get("A", acrylic);
        var frostedBitmap = new GlyphBitmapCache().Get("A", frosted);

        Assert.Equal(standardBitmap.PixelWidth, frostedBitmap.PixelWidth);
        Assert.Equal(standardBitmap.PixelHeight, frostedBitmap.PixelHeight);
        Assert.Equal(standardBitmap.Pixels.Length, frostedBitmap.Pixels.Length);
        Assert.NotEqual(standardBitmap.Pixels, frostedBitmap.Pixels);
        Assert.NotEqual(acrylicBitmap.Pixels, frostedBitmap.Pixels);
    }

    [StaFact]
    public void Frosted_IsDeterministicForTheSameTextAndStyle()
    {
        var style = Frosted(CreateStyle(), 0.7);

        var first = new GlyphBitmapCache().Get("A", style);
        var second = new GlyphBitmapCache().Get("A", style);

        Assert.Equal(first.Pixels, second.Pixels);
        Assert.Equal(first.Pixels, new GlyphBitmapCache().Get("A", style).Pixels);
    }

    [StaTheory]
    [InlineData("A", "Segoe UI", 96.0, 0.6, 1.0, 0xFF, 0xFF, 0xFF, 2.0, "60846A5BBDAABEF64AA441652E74FFA5234B7C3AD708477487070FCCB867EA81")]
    [InlineData("A", "Segoe UI", 64.0, 0.0, 1.0, 0x2E, 0x86, 0xC1, 2.0, "2E56E08FF641E165CCC500BF2F06DF5432DC65F8C8F1E7928C3B9CAB71286E5B")]
    [InlineData("A", "Segoe UI", 64.0, 1.0, 1.5, 0x2E, 0x86, 0xC1, 2.0, "C21465239CC4D943A9642C4DC12D3137F50EEA53CE569637E30E74FEA87F3C30")]
    [InlineData("字", "Microsoft YaHei", 48.0, 1.0, 1.0, 0x2E, 0x86, 0xC1, 2.0, "964E517B1549706A7A0DB56981363A08FFB0E8E8E600728E10B374EB2DD26C92")]
    public void Frosted_AtZeroStrength_MatchesThePreMaterialBaseline(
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

        Assert.Equal(expectedHash, Hash(new GlyphBitmapCache().Get(text, Frosted(style, 0))));
    }

    [StaFact]
    public void Frosted_MeanFillAlpha_DecreasesAsStrengthRises()
    {
        // No outline or glow so the fill is the only layer in the bitmap.
        var fillStyle = CreateStyle(0, Color.FromRgb(0x2E, 0x86, 0xC1), fontSize: 64, outlineThickness: 0);
        var standard = new GlyphBitmapCache().Get("A", fillStyle);
        var interior = new List<int>();
        for (var i = 0; i < standard.Pixels.Length / 4; i++)
        {
            if (standard.Pixels[i * 4 + 3] > 250)
            {
                interior.Add(i);
            }
        }

        Assert.NotEmpty(interior);

        double[] strengths = [0.25, 0.5, 0.75, 1.0];
        var means = new List<double>();
        foreach (var strength in strengths)
        {
            var bitmap = new GlyphBitmapCache().Get("A", Frosted(fillStyle, strength));
            var sum = 0.0;
            foreach (var pixel in interior)
            {
                sum += bitmap.Pixels[pixel * 4 + 3];
            }

            means.Add(sum / interior.Count);
        }

        for (var i = 1; i < means.Count; i++)
        {
            Assert.True(
                means[i] < means[i - 1],
                $"Expected mean fill alpha to drop as strength rises: {string.Join(", ", means)}");
        }

        // 100% is allowed to be highly transparent without any readability floor.
        Assert.True(means[^1] < 128, $"Expected a highly transparent fill at 100%, mean alpha was {means[^1]:F1}.");
    }

    [StaTheory]
    [InlineData(0.3)]
    [InlineData(0.7)]
    [InlineData(1.0)]
    public void Frosted_KeepsEveryPixelPremultiplied(double strength)
    {
        var style = Frosted(CreateStyle(0.8, Color.FromRgb(0x2E, 0x86, 0xC1), fontSize: 64, outlineThickness: 2), strength);
        var bitmap = new GlyphBitmapCache().Get("A", style);

        for (var i = 0; i < bitmap.Pixels.Length; i += 4)
        {
            var b = bitmap.Pixels[i];
            var g = bitmap.Pixels[i + 1];
            var r = bitmap.Pixels[i + 2];
            var a = bitmap.Pixels[i + 3];
            Assert.True(
                r <= a && g <= a && b <= a,
                $"Pixel {i / 4} is not premultiplied: R={r} G={g} B={b} A={a}");
        }
    }

    [StaFact]
    public void Frosted_LeavesPixelsOutsideTheFillUnchanged()
    {
        // Thick outline so the outer stroke ring has pixels well away from the
        // fill edge, plus a visible glow halo.
        var standard = CreateStyle(0.8, Color.FromRgb(0x2E, 0x86, 0xC1), fontSize: 64, outlineThickness: 4);
        var frosted = Frosted(standard, 0.7);

        var standardBitmap = new GlyphBitmapCache().Get("A", standard);
        var frostedBitmap = new GlyphBitmapCache().Get("A", frosted);
        Assert.Equal(standardBitmap.PixelWidth, frostedBitmap.PixelWidth);
        Assert.Equal(standardBitmap.PixelHeight, frostedBitmap.PixelHeight);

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
                    if (standardBitmap.Pixels[idx + c] != frostedBitmap.Pixels[idx + c])
                    {
                        changedOutside++;
                        break;
                    }
                }
            }
        }

        Assert.Equal(0, changedOutside);
    }

    [StaFact]
    public void Frosted_DoesNotLetTheOutlineBleedThroughTheTranslucentFill()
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
        var frostedBitmap = new GlyphBitmapCache().Get("A", Frosted(style, 0.6));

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
            var a = frostedBitmap.Pixels[idx + 3];
            var g = frostedBitmap.Pixels[idx + 1];
            var b = frostedBitmap.Pixels[idx];
            var r = frostedBitmap.Pixels[idx + 2];
            alphaSum += a;

            // The red fill may only be lifted toward white (equal R/G/B share);
            // blue leading red would mean the blue outline is bleeding through.
            Assert.True(b <= r, $"Outline bled through at pixel {i}: R={r} G={g} B={b} A={a}");
            Assert.True(g <= r, $"Unexpected green at pixel {i}: R={r} G={g} B={b} A={a}");
        }

        Assert.True(deepFill > 0, "No opaque red fill pixels found in the standard bake.");
        Assert.True(alphaSum / deepFill < 220, $"Expected a translucent fill, mean alpha was {alphaSum / deepFill:F1}.");
    }

    [StaFact]
    public void Frosted_AddsFineGrainToTheDeepInterior()
    {
        var fillStyle = CreateStyle(0, Color.FromRgb(0x2E, 0x86, 0xC1), fontSize: 64, outlineThickness: 0);
        var standard = new GlyphBitmapCache().Get("A", fillStyle);
        var frosted = new GlyphBitmapCache().Get("A", Frosted(fillStyle, 0.8));

        var alphas = new HashSet<byte>();
        for (var i = 0; i < standard.Pixels.Length / 4; i++)
        {
            if (standard.Pixels[i * 4 + 3] == 255)
            {
                alphas.Add(frosted.Pixels[i * 4 + 3]);
            }
        }

        Assert.True(alphas.Count > 3, $"Expected fine frost grain in the fill, saw {alphas.Count} distinct alpha values.");
    }

    [StaFact]
    public void Frosted_ClearsTheCentreWhileKeepingACrisperContourThanAcrylic()
    {
        // Fill-only bake so the glyph interior is the only layer in the bitmap.
        var standard = CreateStyle(0, Color.FromRgb(0x2E, 0x86, 0xC1), fontSize: 120, outlineThickness: 0);
        var ink = new GlyphBitmapCache().Get("H", standard);
        var acrylic = new GlyphBitmapCache().Get("H", Acrylic(standard, 1.0));
        var frosted = new GlyphBitmapCache().Get("H", Frosted(standard, 1.0));

        var width = ink.PixelWidth;
        var height = ink.PixelHeight;
        var fill = new bool[width * height];
        for (var i = 0; i < fill.Length; i++)
        {
            fill[i] = ink.Pixels[i * 4 + 3] == 255;
        }

        Assert.Contains(fill, value => value);
        var depth = InteriorDepth(fill, width, height);
        var maxDepth = depth.Max();
        Assert.True(maxDepth >= 3, $"Expected glyph strokes thick enough to have a centre, max depth was {maxDepth}.");

        var centreFrosted = new List<double>();
        var centreAcrylic = new List<double>();
        var contourFrosted = new List<double>();
        var contourAcrylic = new List<double>();
        for (var i = 0; i < depth.Length; i++)
        {
            if (depth[i] == maxDepth)
            {
                centreFrosted.Add(frosted.Pixels[i * 4 + 3]);
                centreAcrylic.Add(acrylic.Pixels[i * 4 + 3]);
            }
            else if (depth[i] == 1)
            {
                contourFrosted.Add(frosted.Pixels[i * 4 + 3]);
                contourAcrylic.Add(acrylic.Pixels[i * 4 + 3]);
            }
        }

        Assert.NotEmpty(centreFrosted);
        Assert.NotEmpty(contourFrosted);

        // Higher translucency at the centre: the frosted core clears out more
        // than the acrylic core at the same strength.
        Assert.True(
            centreFrosted.Average() < centreAcrylic.Average() - 4,
            $"Expected the frosted centre to be more translucent: frosted {centreFrosted.Average():F1}, acrylic {centreAcrylic.Average():F1}.");

        // Crisp contour: the frosted fill stays denser at the outline instead
        // of clearing uniformly like acrylic, so the glyph silhouette holds.
        Assert.True(
            contourFrosted.Average() > contourAcrylic.Average() + 40,
            $"Expected the frosted contour to stay crisp: frosted {contourFrosted.Average():F1}, acrylic {contourAcrylic.Average():F1}.");
        Assert.True(contourFrosted.Average() > centreFrosted.Average() * 3);
    }

    /// <summary>
    /// Distance in pixels from each opaque fill pixel to the nearest non-fill
    /// pixel: 1 on the contour, larger toward the stroke centre. Zero outside
    /// the fill.
    /// </summary>
    private static int[] InteriorDepth(bool[] fill, int width, int height)
    {
        var depth = new int[fill.Length];
        var queue = new Queue<int>();
        for (var y = 0; y < height; y++)
        {
            for (var x = 0; x < width; x++)
            {
                var index = y * width + x;
                if (!fill[index])
                {
                    continue;
                }

                var onContour =
                    x == 0 || y == 0 || x == width - 1 || y == height - 1 ||
                    !fill[index - 1] || !fill[index + 1] || !fill[index - width] || !fill[index + width];
                if (onContour)
                {
                    depth[index] = 1;
                    queue.Enqueue(index);
                }
            }
        }

        while (queue.Count > 0)
        {
            var index = queue.Dequeue();
            var x = index % width;
            var y = index / width;
            foreach (var (dx, dy) in new[] { (-1, 0), (1, 0), (0, -1), (0, 1) })
            {
                var nx = x + dx;
                var ny = y + dy;
                if (nx < 0 || ny < 0 || nx >= width || ny >= height)
                {
                    continue;
                }

                var next = ny * width + nx;
                if (!fill[next] || depth[next] != 0)
                {
                    continue;
                }

                depth[next] = depth[index] + 1;
                queue.Enqueue(next);
            }
        }

        return depth;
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

    private static byte AlphaAt(GlyphBitmap bitmap, int x, int y) =>
        bitmap.Pixels[(y * bitmap.PixelWidth + x) * 4 + 3];

    private static (int MinX, int MinY, int MaxX, int MaxY) OpaqueBounds(GlyphBitmap bitmap, byte threshold = 8)
    {
        var pixels = bitmap.Pixels;
        var minX = bitmap.PixelWidth;
        var minY = bitmap.PixelHeight;
        var maxX = -1;
        var maxY = -1;
        for (var y = 0; y < bitmap.PixelHeight; y++)
        {
            for (var x = 0; x < bitmap.PixelWidth; x++)
            {
                if (pixels[(y * bitmap.PixelWidth + x) * 4 + 3] >= threshold)
                {
                    minX = Math.Min(minX, x);
                    maxX = Math.Max(maxX, x);
                    minY = Math.Min(minY, y);
                    maxY = Math.Max(maxY, y);
                }
            }
        }

        return (minX, minY, maxX, maxY);
    }

    private static (double LowMeanAlpha, double HighMeanAlpha, double LowMeanBrightness, double HighMeanBrightness) CompareOuterHalo(
        GlyphBitmap low,
        GlyphBitmap high)
    {
        // The two bakes carry different padding, so align glyph centres before
        // comparing the halo: a pixel's offset from its own glyph maps to the
        // same offset in the other bitmap.
        var lowBounds = OpaqueBounds(low);
        var highBounds = OpaqueBounds(high);
        var lowCx = (lowBounds.MinX + lowBounds.MaxX) / 2.0;
        var lowCy = (lowBounds.MinY + lowBounds.MaxY) / 2.0;
        var highCx = (highBounds.MinX + highBounds.MaxX) / 2.0;
        var highCy = (highBounds.MinY + highBounds.MaxY) / 2.0;

        var lowAlphas = new List<double>();
        var highAlphas = new List<double>();
        var lowBrightness = new List<double>();
        var highBrightness = new List<double>();

        for (var y = 0; y < low.PixelHeight; y++)
        {
            for (var x = 0; x < low.PixelWidth; x++)
            {
                var hx = Math.Clamp((int)Math.Round(x - lowCx + highCx), 0, high.PixelWidth - 1);
                var hy = Math.Clamp((int)Math.Round(y - lowCy + highCy), 0, high.PixelHeight - 1);

                var lowIdx = (y * low.PixelWidth + x) * 4;
                var highIdx = (hy * high.PixelWidth + hx) * 4;
                var lowAlpha = low.Pixels[lowIdx + 3];
                var highAlpha = high.Pixels[highIdx + 3];

                // Opaque pixels are glyph body, not halo; skip any body/halo pair.
                if (lowAlpha >= 250 || highAlpha >= 250)
                {
                    continue;
                }

                // Intersection only: pixels that carry a halo in both bakes, so
                // newly exposed faint tail pixels do not drag the mean down.
                if (lowAlpha < 8 || highAlpha < 8)
                {
                    continue;
                }

                lowAlphas.Add(lowAlpha);
                highAlphas.Add(highAlpha);
                lowBrightness.Add(low.Pixels[lowIdx] + low.Pixels[lowIdx + 1] + low.Pixels[lowIdx + 2]);
                highBrightness.Add(high.Pixels[highIdx] + high.Pixels[highIdx + 1] + high.Pixels[highIdx + 2]);
            }
        }

        return lowAlphas.Count == 0
            ? (0, 0, 0, 0)
            : (lowAlphas.Average(), highAlphas.Average(), lowBrightness.Average(), highBrightness.Average());
    }

    private static List<(byte B, byte G, byte R, byte A)> OutsidePixels(
        GlyphBitmap bitmap,
        (int MinX, int MinY, int MaxX, int MaxY) bounds)
    {
        var result = new List<(byte B, byte G, byte R, byte A)>();
        for (var y = 0; y < bitmap.PixelHeight; y++)
        {
            for (var x = 0; x < bitmap.PixelWidth; x++)
            {
                if (x >= bounds.MinX && x <= bounds.MaxX && y >= bounds.MinY && y <= bounds.MaxY)
                {
                    continue;
                }

                var idx = (y * bitmap.PixelWidth + x) * 4;
                var alpha = bitmap.Pixels[idx + 3];
                if (alpha >= 8)
                {
                    result.Add((bitmap.Pixels[idx], bitmap.Pixels[idx + 1], bitmap.Pixels[idx + 2], alpha));
                }
            }
        }

        return result;
    }
}
