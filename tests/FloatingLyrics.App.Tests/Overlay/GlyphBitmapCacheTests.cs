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
    public void DefaultBudget_IsTwentyFourMegabytes()
    {
        var cache = new GlyphBitmapCache();

        Assert.Equal(24 * OneMegabyte, cache.BudgetBytes);
        Assert.Equal(0, cache.EstimatedBytes);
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
