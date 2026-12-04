using FloatingLyrics.App.Overlay.Rendering;

namespace FloatingLyrics.App.Tests.Overlay;

public class MusicReactiveMappingTests
{
    [Theory]
    [InlineData(1, 1, 1)]
    [InlineData(0, 0, 0)]
    [InlineData(1, 0, 0.6)]
    [InlineData(0, 1, 0.4)]
    public void GlyphEnergy_WeighsLevelAndPunch(double level, double punch, double expected) =>
        Assert.Equal(expected, MusicReactiveMapping.GlyphEnergy(level, punch), 9);

    [Theory]
    [InlineData(0.5, 0.3, 1.0)]
    [InlineData(1, 0.3, 1.3)]
    [InlineData(0, 0.3, 0.7)]
    [InlineData(1, 1.0, 1.3)]
    public void GlyphScaleFactor_MapsEnergyAndClampsIntensity(
        double energy,
        double intensity,
        double expected) =>
        Assert.Equal(expected, MusicReactiveMapping.GlyphScaleFactor(energy, intensity), 9);

    [Theory]
    [InlineData(1, 0, 0.35)]
    [InlineData(0, 1, 0.65)]
    [InlineData(1, 1, 1)]
    public void LinePulse_WeighsLevelAndPunch(double level, double punch, double expected) =>
        Assert.Equal(expected, MusicReactiveMapping.LinePulse(level, punch), 9);

    [Fact]
    public void LineScale_ClampsToOneAndMax()
    {
        Assert.Equal(1.1, MusicReactiveMapping.LineScale(1, 0.3, 1.1), 9);
        Assert.Equal(1.3, MusicReactiveMapping.LineScale(1, 0.3, 2), 9);
        Assert.Equal(1.0, MusicReactiveMapping.LineScale(0, 0.3, 2), 9);
    }

    [Fact]
    public void ScaleLimit_ReservesWindowPaddingAndCapsAt130Percent()
    {
        Assert.Equal(1.3, MusicReactiveMapping.ScaleLimit(600, 200, 120), 9);
        Assert.Equal(1.064, MusicReactiveMapping.ScaleLimit(3000, 200, 120), 3);
    }
}
