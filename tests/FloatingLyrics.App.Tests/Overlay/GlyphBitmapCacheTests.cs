using System.Windows;
using System.Windows.Media;
using FloatingLyrics.App.Overlay;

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

    private static GlyphStyle CreateStyle() => new(
        "Segoe UI",
        96,
        FontWeights.Normal,
        Colors.White,
        Colors.Black,
        2,
        0.6,
        1);
}
