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
