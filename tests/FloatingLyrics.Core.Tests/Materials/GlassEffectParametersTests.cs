using System.Linq;
using FloatingLyrics.Core.Config;
using FloatingLyrics.Core.Materials;

namespace FloatingLyrics.Core.Tests.Materials;

/// <summary>
/// The pure recipe-to-Win2D parameter mapping: every recipe dimension lands in
/// its named effect parameter, the graph follows material and strength
/// monotonically, acrylic and frosted produce distinct graphs and no GPU
/// device is ever involved.
/// </summary>
public class GlassEffectParametersTests
{
    [Fact]
    public void FromRecipe_MapsEveryRecipeDimension()
    {
        var recipe = new GlyphMaterialRecipe(3.5, 0.42, 0.61, 0.58, 0.33, 0.17, 0.04, 0.7, 0.35);

        var effects = GlassEffectParameters.FromRecipe(recipe);

        Assert.Equal(3.5, effects.BlurAmount);
        Assert.Equal(0.42, effects.TintOpacity);
        Assert.Equal(0.61, effects.LuminosityOpacity);
        Assert.Equal(0.58, effects.HighlightOpacity);
        Assert.Equal(0.33, effects.RefractionStrength);
        Assert.Equal(0.17, effects.DispersionStrength);
        Assert.Equal(0.04, effects.NoiseOpacity);
        Assert.Equal(0.3, effects.SurfaceOpacity, 10);
        Assert.Equal(0.35, effects.Matte);
    }

    [Fact]
    public void NoMaterial_ProducesAnInertEffectGraph()
    {
        var effects = GlassEffectParameters.FromRecipe(GlyphMaterialRecipe.None);

        Assert.Equal(0, effects.BlurAmount);
        Assert.Equal(0, effects.TintOpacity);
        Assert.Equal(0, effects.LuminosityOpacity);
        Assert.Equal(0, effects.HighlightOpacity);
        Assert.Equal(0, effects.RefractionStrength);
        Assert.Equal(0, effects.DispersionStrength);
        Assert.Equal(0, effects.NoiseOpacity);
        Assert.Equal(1, effects.SurfaceOpacity);
        Assert.Equal(0, effects.Matte);
    }

    [Theory]
    [InlineData(GlyphMaterial.Acrylic)]
    [InlineData(GlyphMaterial.Frosted)]
    public void EffectParameters_FollowStrengthMonotonically(GlyphMaterial material)
    {
        double[] strengths = [0, 0.25, 0.5, 0.75, 1.0];
        var previous = GlassEffectParameters.FromMaterial(material, 0);
        for (var index = 1; index < strengths.Length; index++)
        {
            var current = GlassEffectParameters.FromMaterial(material, strengths[index]);
            var label = $"{material} at strength {strengths[index]}";

            Assert.True(current.BlurAmount > previous.BlurAmount, $"BlurAmount did not grow: {label}");
            Assert.True(current.TintOpacity > previous.TintOpacity, $"TintOpacity did not grow: {label}");
            Assert.True(current.LuminosityOpacity > previous.LuminosityOpacity, $"LuminosityOpacity did not grow: {label}");
            Assert.True(current.HighlightOpacity > previous.HighlightOpacity, $"HighlightOpacity did not grow: {label}");
            Assert.True(current.RefractionStrength > previous.RefractionStrength, $"RefractionStrength did not grow: {label}");
            Assert.True(current.DispersionStrength > previous.DispersionStrength, $"DispersionStrength did not grow: {label}");
            Assert.True(current.NoiseOpacity > previous.NoiseOpacity, $"NoiseOpacity did not grow: {label}");
            Assert.True(current.Matte > previous.Matte, $"Matte did not grow: {label}");

            // The glass layer itself gets clearer as the material gets stronger.
            Assert.True(current.SurfaceOpacity < previous.SurfaceOpacity, $"SurfaceOpacity did not clear: {label}");

            previous = current;
        }
    }

    [Fact]
    public void AcrylicAndFrosted_MapToDistinctEffectGraphs()
    {
        var acrylic = GlassEffectParameters.FromMaterial(GlyphMaterial.Acrylic, 1);
        var frosted = GlassEffectParameters.FromMaterial(GlyphMaterial.Frosted, 1);

        Assert.NotEqual(acrylic, frosted);

        // Frosted: heavier blur, more tint and luminosity haze.
        Assert.True(frosted.BlurAmount > acrylic.BlurAmount);
        Assert.True(frosted.TintOpacity > acrylic.TintOpacity);
        Assert.True(frosted.LuminosityOpacity > acrylic.LuminosityOpacity);

        // Acrylic: clear-coat highlight, refraction and dispersion, clearer surface.
        Assert.True(acrylic.HighlightOpacity > frosted.HighlightOpacity * 4);
        Assert.True(acrylic.RefractionStrength > frosted.RefractionStrength * 3);
        Assert.True(acrylic.DispersionStrength > frosted.DispersionStrength * 3);
        Assert.True(acrylic.SurfaceOpacity < frosted.SurfaceOpacity);

        // Frosted maps to the matte transfer, acrylic stays vivid.
        Assert.True(frosted.Matte > acrylic.Matte * 4);
        Assert.InRange(frosted.Matte, 0.9, 1.0);
    }

    [Fact]
    public void StandardMaterial_MapsToTheInertGraph()
    {
        Assert.Equal(GlassEffectParameters.FromRecipe(GlyphMaterialRecipe.None), GlassEffectParameters.FromMaterial(GlyphMaterial.Standard, 0.8));
    }

    [Fact]
    public void Mapping_IsDeterministic()
    {
        var first = GlassEffectParameters.FromMaterial(GlyphMaterial.Acrylic, 0.4);
        var second = GlassEffectParameters.FromMaterial(GlyphMaterial.Acrylic, 0.4);

        Assert.Equal(first, second);
        Assert.Equal(
            GlassEffectParameters.FromMaterial(GlyphMaterial.Frosted, 0.9),
            GlassEffectParameters.FromRecipe(GlyphMaterialPolicy.BuildRecipe(GlyphMaterial.Frosted, 0.9)));

        var values = new double[]
        {
            first.BlurAmount,
            first.TintOpacity,
            first.LuminosityOpacity,
            first.HighlightOpacity,
            first.RefractionStrength,
            first.DispersionStrength,
            first.NoiseOpacity,
            first.SurfaceOpacity,
            first.Matte,
        };
        Assert.All(values, value => Assert.True(double.IsFinite(value)));
        Assert.All(values, value => Assert.InRange(value, 0, 100));
    }
}
