using FloatingLyrics.App.Overlay.Rendering;

namespace FloatingLyrics.App.Tests.Overlay;

public class GlyphSizeRandomTests
{
    [Fact]
    public void Factor_IsInRange()
    {
        var factor = GlyphSizeRandom.Factor(1234, 0, 0.3);

        Assert.InRange(factor, 0.7, 1.3);
    }

    [Fact]
    public void Factor_IsDeterministicForTheSameSeedAndIndex()
    {
        Assert.Equal(
            GlyphSizeRandom.Factor(1234, 7, 0.3),
            GlyphSizeRandom.Factor(1234, 7, 0.3));
    }

    [Fact]
    public void Factor_ReturnsOneWhenVariationIsZero()
    {
        Assert.Equal(1, GlyphSizeRandom.Factor(1234, 3, 0));
        Assert.Equal(1, GlyphSizeRandom.Factor(-99, 3, -0.5));
    }

    [Fact]
    public void Factor_DiffersAcrossIndexesForTheSameSeed()
    {
        var factors = Enumerable.Range(0, 8)
            .Select(index => GlyphSizeRandom.Factor(1234, index, 0.3))
            .Distinct()
            .Count();

        Assert.True(factors >= 2, $"Expected at least two distinct factors, got {factors}.");
    }

    [Fact]
    public void SeedForLine_IsDeterministic()
    {
        Assert.Equal(
            GlyphSizeRandom.SeedForLine(3, 123456789L),
            GlyphSizeRandom.SeedForLine(3, 123456789L));
    }

    [Fact]
    public void SeedForLine_DiffersForDifferentInputs()
    {
        Assert.NotEqual(
            GlyphSizeRandom.SeedForLine(0, 100L),
            GlyphSizeRandom.SeedForLine(1, 100L));
        Assert.NotEqual(
            GlyphSizeRandom.SeedForLine(0, 100L),
            GlyphSizeRandom.SeedForLine(0, 200L));
    }

    [Fact]
    public void Unit_IsDeterministicAndInUnitRange()
    {
        var first = GlyphSizeRandom.Unit(42, 5);
        var second = GlyphSizeRandom.Unit(42, 5);

        Assert.Equal(first, second);
        Assert.InRange(first, 0, 1);
    }

    [Theory]
    [InlineData(28.123, 28.1)]
    [InlineData(7, 8)]
    [InlineData(201, 200)]
    public void QuantizeFontSize_ClampsAndRoundsToFiveHundredths(double fontSize, double expected)
    {
        var quantized = GlyphSizeRandom.QuantizeFontSize(fontSize);

        Assert.Equal(expected, quantized, 6);
        var steps = quantized / 0.05;
        Assert.Equal(Math.Round(steps), steps, 6);
    }
}
