using FloatingLyrics.Core.Cover;

namespace FloatingLyrics.Core.Tests.Cover;

/// <summary>
/// The Core cover palette value type and the built-in demo palette: five opaque
/// readable colours in palette order with the primary first, deterministic so
/// the settings stage and swatches preview the same colours on every run.
/// </summary>
public class CoverPaletteTests
{
    [Fact]
    public void DemoPalette_HasFiveReadableDistinctColoursWithPrimaryFirst()
    {
        var palette = DemoCoverPalette.Default;
        var colors = palette.Colors;

        Assert.Equal(CoverPalette.ColorCount, colors.Count);
        Assert.Equal(colors.Count, colors.Distinct().Count());
        Assert.Equal(palette.Primary, colors[0]);

        foreach (var color in colors)
        {
            var max = Math.Max(color.Red, Math.Max(color.Green, color.Blue));
            var min = Math.Min(color.Red, Math.Min(color.Green, color.Blue));

            // Readable on arbitrary desktops: neither near-black, washed out
            // towards white, nor grey enough to lose its hue.
            Assert.True(max >= 0x80, $"{color} is too dark to read.");
            Assert.True(min <= 0xC0, $"{color} is washed out towards white.");
            Assert.True(max - min >= 0x40, $"{color} is too grey to carry a hue.");
        }
    }

    [Fact]
    public void DemoPalette_IsADeterministicConstant()
    {
        var first = DemoCoverPalette.Default;
        var second = DemoCoverPalette.Default;

        Assert.Equal(first, second);
        Assert.Equal(first.Colors, second.Colors);
    }

    [Fact]
    public void Indexer_FollowsPaletteOrderStartingAtThePrimary()
    {
        var palette = CreatePalette();

        Assert.Equal(palette.Primary, palette[0]);
        Assert.Equal(new CoverColor(4, 5, 6), palette[1]);
        Assert.Equal(new CoverColor(13, 14, 15), palette[4]);
        Assert.Throws<ArgumentOutOfRangeException>(() => palette[5]);
        Assert.Throws<ArgumentOutOfRangeException>(() => palette[-1]);
        Assert.Equal([palette[0], palette[1], palette[2], palette[3], palette[4]], palette.Colors);
    }

    [Fact]
    public void Equality_ComparesAllFiveColours()
    {
        var first = CreatePalette();
        var same = CreatePalette();
        var different = new CoverPalette(
            new CoverColor(1, 2, 3),
            new CoverColor(4, 5, 6),
            new CoverColor(7, 8, 9),
            new CoverColor(10, 11, 12),
            new CoverColor(13, 14, 99));

        Assert.Equal(first, same);
        Assert.NotEqual(first, different);
    }

    [Fact]
    public void CoverColor_FormatsAsRgbHex() =>
        Assert.Equal("#1A2B3C", new CoverColor(0x1A, 0x2B, 0x3C).ToHex());

    private static CoverPalette CreatePalette() => new(
        new CoverColor(1, 2, 3),
        new CoverColor(4, 5, 6),
        new CoverColor(7, 8, 9),
        new CoverColor(10, 11, 12),
        new CoverColor(13, 14, 15));
}
