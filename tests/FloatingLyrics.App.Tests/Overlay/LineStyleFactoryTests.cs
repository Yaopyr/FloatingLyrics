using System.Linq;
using System.Windows.Media;
using FloatingLyrics.App.Overlay;
using FloatingLyrics.Core.Config;
using FloatingLyrics.Core.Cover;
using FloatingLyrics.Core.Materials;
using Color = System.Windows.Media.Color;

namespace FloatingLyrics.App.Tests.Overlay;

public class LineStyleFactoryTests
{
    private const double BaseFontSize = 28;

    // Independent fixtures: the cover palette and the WPF colours it must map
    // to, kept apart from the production mapping so the test cannot agree with
    // a broken conversion by construction.
    private static readonly CoverPalette CoverPalette = new(
        new CoverColor(0xE8, 0x5D, 0x3A),
        new CoverColor(0x1F, 0xB8, 0xA6),
        new CoverColor(0xD9, 0x4F, 0xE0),
        new CoverColor(0x7A, 0xC9, 0x43),
        new CoverColor(0xE0, 0xC4, 0x3A));

    private static readonly Color[] CoverColors =
    [
        Color.FromRgb(0xE8, 0x5D, 0x3A),
        Color.FromRgb(0x1F, 0xB8, 0xA6),
        Color.FromRgb(0xD9, 0x4F, 0xE0),
        Color.FromRgb(0x7A, 0xC9, 0x43),
        Color.FromRgb(0xE0, 0xC4, 0x3A),
    ];

    // The preset Neon colours the manual random path resolves to; disjoint from
    // the cover fixture so a leaked manual colour is visible.
    private static readonly Color[] NeonColors =
    [
        Color.FromRgb(0x4F, 0xE3, 0xFF),
        Color.FromRgb(0xFF, 0x5C, 0xD6),
        Color.FromRgb(0xB5, 0x7C, 0xFF),
        Color.FromRgb(0x66, 0xFF, 0xB2),
        Color.FromRgb(0xFF, 0xE4, 0x5C),
    ];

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
    [InlineData(GlyphMaterial.Frosted, 0.4)]
    [InlineData(GlyphMaterial.Frosted, 1.0)]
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

    [Fact]
    public void MaterialResolution_WithoutCapabilities_ResolvesToMaterialFallbackWithTheRecipe()
    {
        var config = CreateConfig(FontSizeVariationMode.Off, 0);
        config.Appearance.Material = GlyphMaterial.Acrylic;
        config.Appearance.MaterialStrength = 0.7;

        // No capabilities supplied: the default is "glass unavailable", so the
        // active material resolves to the clean baked fallback.
        var style = new LineStyleFactory().Create(config, 0, 1.0, new Random(1));

        Assert.Equal(GlyphRenderMode.MaterialFallback, style.RenderMode);
        Assert.Equal(GlyphMaterial.Acrylic, style.Material);
        Assert.Equal(0.7, style.MaterialStrength, 6);
        Assert.Equal(GlyphMaterialPolicy.BuildRecipe(GlyphMaterial.Acrylic, 0.7), style.Recipe);
        Assert.NotEqual(GlyphMaterialRecipe.None, style.Recipe);
    }

    [Fact]
    public void MaterialResolution_WithGlassCapabilities_ResolvesToGlassWithTheRecipe()
    {
        var config = CreateConfig(FontSizeVariationMode.Off, 0);
        config.Appearance.Material = GlyphMaterial.Frosted;
        config.Appearance.MaterialStrength = 0.6;

        var style = new LineStyleFactory().Create(
            config,
            0,
            1.0,
            new Random(1),
            materialCapabilities: GlyphMaterialCapabilities.GlassReady);

        Assert.Equal(GlyphRenderMode.Glass, style.RenderMode);
        Assert.Equal(GlyphMaterial.Frosted, style.Material);
        Assert.Equal(0.6, style.MaterialStrength, 6);
        Assert.Equal(GlyphMaterialPolicy.BuildRecipe(GlyphMaterial.Frosted, 0.6), style.Recipe);
    }

    [Theory]
    [InlineData(GlyphMaterial.Standard, 0.8)]
    [InlineData(GlyphMaterial.Acrylic, 0)]
    [InlineData(GlyphMaterial.Frosted, 0)]
    public void MaterialResolution_StandardOrZeroStrength_StaysStandardWithNoRecipe(GlyphMaterial material, double strength)
    {
        var config = CreateConfig(FontSizeVariationMode.Off, 0);
        config.Appearance.Material = material;
        config.Appearance.MaterialStrength = strength;

        var style = new LineStyleFactory().Create(
            config,
            0,
            1.0,
            new Random(1),
            materialCapabilities: GlyphMaterialCapabilities.GlassReady);

        Assert.Equal(GlyphRenderMode.Standard, style.RenderMode);
        Assert.Equal(GlyphMaterialRecipe.None, style.Recipe);
        Assert.Equal(material, style.Material);
        Assert.Equal(strength, style.MaterialStrength, 6);
    }

    [Fact]
    public void MaterialResolution_NaNStrength_FallsBackToTheHalfStrengthDefault()
    {
        var config = CreateConfig(FontSizeVariationMode.Off, 0);
        config.Appearance.Material = GlyphMaterial.Acrylic;
        config.Appearance.MaterialStrength = double.NaN;

        var style = new LineStyleFactory().Create(
            config,
            0,
            1.0,
            new Random(1),
            materialCapabilities: GlyphMaterialCapabilities.GlassReady);

        Assert.Equal(GlyphRenderMode.Glass, style.RenderMode);
        Assert.Equal(0.5, style.MaterialStrength, 6);
        Assert.Equal(GlyphMaterialPolicy.BuildRecipe(GlyphMaterial.Acrylic, 0.5), style.Recipe);
    }

    [Fact]
    public void MaterialFallback_CoverTint_SuppliesTheTintPaletteAndKeepsOutlineAndRecipe()
    {
        var config = CreateConfig(FontSizeVariationMode.Off, 0);
        config.Appearance.ColorMode = ColorMode.RandomColor;
        config.Appearance.Palette = PalettePreset.Neon;
        config.Appearance.CoverTint = true;
        config.Appearance.OutlineColor = "#112233";
        config.Appearance.Material = GlyphMaterial.Acrylic;
        config.Appearance.MaterialStrength = 0.6;

        var style = new LineStyleFactory().Create(config, 0, 1.0, new Random(1), CoverPalette);

        Assert.Equal(GlyphRenderMode.MaterialFallback, style.RenderMode);
        Assert.True(style.RandomColor);
        Assert.Equal(CoverColors, style.Palette.ToArray());
        Assert.Contains(style.BaseColor, CoverColors);
        Assert.Equal(Color.FromRgb(0x11, 0x22, 0x33), style.OutlineColor);
        Assert.Equal(GlyphMaterialPolicy.BuildRecipe(GlyphMaterial.Acrylic, 0.6), style.Recipe);
    }

    [Fact]
    public void GlassMode_SingleColorCoverTint_UsesTheCoverPrimaryAsTintAndKeepsManualOutline()
    {
        var config = CreateConfig(FontSizeVariationMode.Off, 0);
        config.Appearance.ColorMode = ColorMode.SingleColor;
        config.Appearance.SingleColor = "#123456";
        config.Appearance.CoverTint = true;
        config.Appearance.OutlineColor = "#112233";
        config.Appearance.Material = GlyphMaterial.Frosted;
        config.Appearance.MaterialStrength = 0.8;

        var style = new LineStyleFactory().Create(
            config,
            0,
            1.0,
            new Random(1),
            CoverPalette,
            GlyphMaterialCapabilities.GlassReady);

        Assert.Equal(GlyphRenderMode.Glass, style.RenderMode);
        Assert.False(style.RandomColor);
        Assert.Equal(CoverColors[0], style.BaseColor);
        Assert.Equal(Color.FromRgb(0x11, 0x22, 0x33), style.OutlineColor);
        Assert.Equal(GlyphMaterialPolicy.BuildRecipe(GlyphMaterial.Frosted, 0.8), style.Recipe);
    }

    [Fact]
    public void StandardMaterial_IgnoresGlassCapabilitiesAndKeepsTheManualColourPath()
    {
        var config = CreateConfig(FontSizeVariationMode.Off, 0);
        config.Appearance.ColorMode = ColorMode.SingleColor;
        config.Appearance.SingleColor = "#123456";
        config.Appearance.CoverTint = true;
        config.Appearance.Material = GlyphMaterial.Standard;
        config.Appearance.MaterialStrength = 0.9;

        var style = new LineStyleFactory().Create(
            config,
            0,
            1.0,
            new Random(1),
            CoverPalette,
            GlyphMaterialCapabilities.GlassReady);

        // Standard keeps the standard render mode and zero recipe; cover tint
        // still resolves the base colour exactly as before.
        Assert.Equal(GlyphRenderMode.Standard, style.RenderMode);
        Assert.Equal(GlyphMaterialRecipe.None, style.Recipe);
        Assert.Equal(CoverColors[0], style.BaseColor);
        Assert.Equal(0.9, style.MaterialStrength, 6);
    }

    [Fact]
    public void CoverTint_SingleColor_UsesCoverPrimaryAndDisablesRandomColor()
    {
        var config = CreateConfig(FontSizeVariationMode.Off, 0);
        config.Appearance.ColorMode = ColorMode.SingleColor;
        config.Appearance.SingleColor = "#123456";
        config.Appearance.CoverTint = true;

        var style = new LineStyleFactory().Create(config, 0, 1.0, new Random(1), CoverPalette);

        Assert.False(style.RandomColor);
        Assert.Equal(CoverColors[0], style.BaseColor);

        // The outline colour stays manual while cover tinting is on.
        Assert.Equal(Color.FromRgb(0x00, 0x00, 0xFF), style.OutlineColor);
    }

    [Fact]
    public void CoverTint_RandomColor_ReplacesThePaletteWithTheFiveCoverColours()
    {
        var config = CreateConfig(FontSizeVariationMode.Off, 0);
        config.Appearance.ColorMode = ColorMode.RandomColor;
        config.Appearance.Palette = PalettePreset.Neon;
        config.Appearance.CoverTint = true;

        var style = new LineStyleFactory().Create(config, 0, 1.0, new Random(1), CoverPalette);

        Assert.True(style.RandomColor);
        Assert.Equal(CoverColors, style.Palette.ToArray());
        Assert.Contains(style.BaseColor, style.Palette);
    }

    [Fact]
    public void CoverTint_RandomColor_PicksEveryLineFromTheCoverPaletteOnly()
    {
        var config = CreateConfig(FontSizeVariationMode.Off, 0);
        config.Appearance.ColorMode = ColorMode.RandomColor;
        config.Appearance.Palette = PalettePreset.Custom;
        config.Appearance.CustomPalette = ["#010203", "#040506"];
        config.Appearance.CoverTint = true;
        var factory = new LineStyleFactory();
        var random = new Random(7);

        for (var line = 0; line < 20; line++)
        {
            var style = factory.Create(config, line, 1.0, random, CoverPalette);

            Assert.True(style.RandomColor);
            Assert.Contains(style.BaseColor, CoverColors);
            Assert.DoesNotContain(style.BaseColor, NeonColors);
        }
    }

    [Fact]
    public void CoverTint_KeepsOutlineGlowAndMaterialUntouched()
    {
        var config = CreateConfig(FontSizeVariationMode.Off, 0);
        config.Appearance.ColorMode = ColorMode.RandomColor;
        config.Appearance.CoverTint = true;
        config.Appearance.OutlineColor = "#112233";
        config.Appearance.GlowStrength = 0.4;
        config.Appearance.Material = GlyphMaterial.Acrylic;
        config.Appearance.MaterialStrength = 0.7;

        var style = new LineStyleFactory().Create(config, 0, 1.0, new Random(1), CoverPalette);

        Assert.Equal(Color.FromRgb(0x11, 0x22, 0x33), style.OutlineColor);
        Assert.Equal(0.4, style.GlowStrength, 6);
        Assert.Equal(GlyphMaterial.Acrylic, style.Material);
        Assert.Equal(0.7, style.MaterialStrength, 6);
    }

    [Fact]
    public void CoverTintOff_IgnoresTheCoverPaletteInBothModes()
    {
        var factory = new LineStyleFactory();

        var single = CreateConfig(FontSizeVariationMode.Off, 0);
        single.Appearance.ColorMode = ColorMode.SingleColor;
        single.Appearance.SingleColor = "#123456";
        var singleManual = factory.Create(single, 0, 1.0, new Random(1));
        var singlePassed = factory.Create(single, 0, 1.0, new Random(1), CoverPalette);
        Assert.False(singlePassed.RandomColor);
        Assert.Equal(Color.FromRgb(0x12, 0x34, 0x56), singlePassed.BaseColor);
        Assert.Equal(singleManual.BaseColor, singlePassed.BaseColor);
        Assert.Equal(singleManual.Palette.ToArray(), singlePassed.Palette.ToArray());

        var random = CreateConfig(FontSizeVariationMode.Off, 0);
        random.Appearance.ColorMode = ColorMode.RandomColor;
        random.Appearance.Palette = PalettePreset.Neon;
        var randomManual = factory.Create(random, 0, 1.0, new Random(1));
        var randomPassed = factory.Create(random, 0, 1.0, new Random(1), CoverPalette);
        Assert.True(randomPassed.RandomColor);
        Assert.Equal(NeonColors, randomPassed.Palette.ToArray());
        Assert.Equal(randomManual.BaseColor, randomPassed.BaseColor);
        Assert.Equal(randomManual.Palette.ToArray(), randomPassed.Palette.ToArray());
        Assert.DoesNotContain(randomPassed.BaseColor, CoverColors);
    }

    [Fact]
    public void CoverTintOn_WithNullPalette_FallsBackToManualColours()
    {
        var factory = new LineStyleFactory();

        var single = CreateConfig(FontSizeVariationMode.Off, 0);
        single.Appearance.ColorMode = ColorMode.SingleColor;
        single.Appearance.SingleColor = "#123456";
        single.Appearance.CoverTint = true;
        var singleStyle = factory.Create(single, 0, 1.0, new Random(1), coverPalette: null);
        Assert.False(singleStyle.RandomColor);
        Assert.Equal(Color.FromRgb(0x12, 0x34, 0x56), singleStyle.BaseColor);

        var random = CreateConfig(FontSizeVariationMode.Off, 0);
        random.Appearance.ColorMode = ColorMode.RandomColor;
        random.Appearance.Palette = PalettePreset.Neon;
        random.Appearance.CoverTint = true;
        var randomStyle = factory.Create(random, 0, 1.0, new Random(1), coverPalette: null);
        Assert.True(randomStyle.RandomColor);
        Assert.Equal(NeonColors, randomStyle.Palette.ToArray());
        Assert.Contains(randomStyle.BaseColor, NeonColors);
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
