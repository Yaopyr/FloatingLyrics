using FloatingLyrics.App.Overlay;
using FloatingLyrics.Core.Config;

namespace FloatingLyrics.App.Tests.Overlay;

public class LineStyleFactoryTests
{
    private const double BaseFontSize = 28;

    [Fact]
    public void WholeLine_ScalesTheFontOncePerLine()
    {
        var config = CreateConfig(FontSizeVariationMode.WholeLine, 0.2);

        var style = new LineStyleFactory().Create(config, 0, 1.0, new Random(1));

        Assert.NotEqual(BaseFontSize, style.FontSize);
        Assert.Equal(0, style.GlyphSizeVariation);
        Assert.Equal(0, style.GlyphSizeSeed);
    }

    [Fact]
    public void PerCharacter_KeepsTheBaseFontAndExposesTheVariation()
    {
        var config = CreateConfig(FontSizeVariationMode.PerCharacter, 0.2);

        var style = new LineStyleFactory().Create(config, 0, 1.0, new Random(1));

        Assert.Equal(BaseFontSize, style.FontSize);
        Assert.Equal(0.2, style.GlyphSizeVariation);
        Assert.Equal(0, style.GlyphSizeSeed);
    }

    [Fact]
    public void Off_KeepsTheBaseFontAndNoVariation()
    {
        var config = CreateConfig(FontSizeVariationMode.Off, 0.2);

        var style = new LineStyleFactory().Create(config, 0, 1.0, new Random(1));

        Assert.Equal(BaseFontSize, style.FontSize);
        Assert.Equal(0, style.GlyphSizeVariation);
        Assert.Equal(0, style.GlyphSizeSeed);
    }

    [Fact]
    public void PerCharacter_ClampsVariationToTheSupportedRange()
    {
        var config = CreateConfig(FontSizeVariationMode.PerCharacter, 0.9);

        var style = new LineStyleFactory().Create(config, 0, 1.0, new Random(1));

        Assert.Equal(0.3, style.GlyphSizeVariation);
    }

    private static AppConfig CreateConfig(FontSizeVariationMode mode, double variation)
    {
        var config = new AppConfig();
        config.Appearance.FontSize = BaseFontSize;
        config.Appearance.FontSizeVariation = variation;
        config.Appearance.FontSizeVariationMode = mode;
        return config;
    }
}
