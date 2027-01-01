using System.Linq;
using System.Windows.Media;
using FloatingLyrics.App.Overlay;
using FloatingLyrics.Core.Config;
using Color = System.Windows.Media.Color;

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

    [Fact]
    public void RandomColor_EnablesPerGlyphPaletteColor()
    {
        var config = CreateConfig(FontSizeVariationMode.Off, 0);
        config.Appearance.ColorMode = ColorMode.RandomColor;
        config.Appearance.Palette = PalettePreset.Neon;

        var style = new LineStyleFactory().Create(config, 0, 1.0, new Random(1));

        Assert.True(style.RandomColor);
        Assert.NotEmpty(style.Palette);
        Assert.Contains(style.BaseColor, style.Palette);
    }

    [Fact]
    public void SingleColor_UsesConfiguredColorAndNoRandomColor()
    {
        var config = CreateConfig(FontSizeVariationMode.Off, 0);
        config.Appearance.ColorMode = ColorMode.SingleColor;
        config.Appearance.SingleColor = "#123456";

        var style = new LineStyleFactory().Create(config, 0, 1.0, new Random(1));

        Assert.False(style.RandomColor);
        Assert.Equal(Color.FromRgb(0x12, 0x34, 0x56), style.BaseColor);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(0.3)]
    [InlineData(0.8)]
    public void GlowStrength_PassesThroughUnchanged(double strength)
    {
        var config = CreateConfig(FontSizeVariationMode.Off, 0);
        config.Appearance.GlowStrength = strength;

        var style = new LineStyleFactory().Create(config, 0, 1.0, new Random(1));

        Assert.Equal(strength, style.GlowStrength, 6);
    }

    [Fact]
    public void GlyphMaterial_DefaultsToStandardAtHalfStrength()
    {
        var config = CreateConfig(FontSizeVariationMode.Off, 0);

        var style = new LineStyleFactory().Create(config, 0, 1.0, new Random(1));

        Assert.Equal(GlyphMaterial.Standard, style.Material);
        Assert.Equal(0.5, style.MaterialStrength);
    }

    [Theory]
    [InlineData(GlyphMaterial.Acrylic, 0.25)]
    [InlineData(GlyphMaterial.Acrylic, 1.0)]
    [InlineData(GlyphMaterial.Standard, 0.8)]
    public void GlyphMaterialAndStrength_PassThroughUnchanged(GlyphMaterial material, double strength)
    {
        var config = CreateConfig(FontSizeVariationMode.Off, 0);
        config.Appearance.Material = material;
        config.Appearance.MaterialStrength = strength;

        var style = new LineStyleFactory().Create(config, 0, 1.0, new Random(1));

        Assert.Equal(material, style.Material);
        Assert.Equal(strength, style.MaterialStrength, 6);
    }

    [Theory]
    [InlineData(-1, 0)]
    [InlineData(2, 1)]
    public void MaterialStrength_IsClampedToZeroOne(double raw, double clamped)
    {
        var config = CreateConfig(FontSizeVariationMode.Off, 0);
        config.Appearance.Material = GlyphMaterial.Acrylic;
        config.Appearance.MaterialStrength = raw;

        var style = new LineStyleFactory().Create(config, 0, 1.0, new Random(1));

        Assert.Equal(clamped, style.MaterialStrength, 6);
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
