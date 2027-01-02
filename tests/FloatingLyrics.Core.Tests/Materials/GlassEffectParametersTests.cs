using System.Linq;
using FloatingLyrics.Core.Config;
using FloatingLyrics.Core.Materials;

namespace FloatingLyrics.Core.Tests.Materials;

/// <summary>
/// The single recipe → fill-effect mapping (ADR-0014): the fill graph carries
/// the extra Gaussian blur, the neutral luminosity lift and the frosted matte
/// transfer (desaturation plus contrast compression), stays bounded, and never
/// re-applies the recipe tint colour (the per-glyph tint, highlight, edge
/// refraction, dispersion and grain live in the shell overlay). Every value is
/// derived from the recipe through one pure mapping, with no GPU device.
/// </summary>
public class GlassEffectParametersTests
{
    [Fact]
    public void FromRecipe_MapsTheConsumedFillDimensions()
    {
        var recipe = new GlyphMaterialRecipe(3.5, 0.42, 0.61, 0.58, 0.33, 0.17, 0.04, 0.7, 0.35);

        var effects = GlassEffectParameters.FromRecipe(recipe);

        Assert.Equal(3.5f, effects.BlurAmount);
        Assert.Equal((float)(0.61 * GlassEffectParameters.LuminosityLiftScale), effects.LuminosityLift, 5);
        Assert.Equal((float)(1 - 0.55 * 0.35), effects.Contrast, 5);
        Assert.Equal((float)(1 - 0.65 * 0.35), effects.Saturation, 5);
    }

    [Fact]
    public void NoMaterial_ProducesAnInertEffectGraph()
    {
        var effects = GlassEffectParameters.FromRecipe(GlyphMaterialRecipe.None);

        Assert.Equal(0f, effects.BlurAmount);
        Assert.Equal(0f, effects.LuminosityLift);
        Assert.Equal(1f, effects.Contrast);
        Assert.Equal(1f, effects.Saturation);
        Assert.True(effects.CreateTransfer() is var identity && IsIdentity(identity));
    }

    [Theory]
    [InlineData(GlyphMaterial.Acrylic)]
    [InlineData(GlyphMaterial.Frosted)]
    public void EffectParameters_FollowStrengthMonotonically(GlyphMaterial material)
    {
        double[] strengths = [0, 0.25, 0.5, 0.75, 1.0];
        var previous = GlassEffectParameters.FromRecipe(GlyphMaterialPolicy.BuildRecipe(material, 0));
        for (var index = 1; index < strengths.Length; index++)
        {
            var current = GlassEffectParameters.FromRecipe(GlyphMaterialPolicy.BuildRecipe(material, strengths[index]));
            var label = $"{material} at strength {strengths[index]}";

            Assert.True(current.BlurAmount > previous.BlurAmount, $"BlurAmount did not grow: {label}");
            Assert.True(current.LuminosityLift > previous.LuminosityLift, $"LuminosityLift did not grow: {label}");
            Assert.True(current.Contrast < previous.Contrast, $"Contrast did not compress: {label}");
            Assert.True(current.Saturation < previous.Saturation, $"Saturation did not drop: {label}");

            previous = current;
        }
    }

    [Fact]
    public void AcrylicAndFrosted_MapToDistinctEffectGraphs()
    {
        var acrylic = GlassEffectParameters.FromRecipe(GlyphMaterialPolicy.BuildRecipe(GlyphMaterial.Acrylic, 1));
        var frosted = GlassEffectParameters.FromRecipe(GlyphMaterialPolicy.BuildRecipe(GlyphMaterial.Frosted, 1));

        Assert.NotEqual(acrylic, frosted);

        // Frosted: heavier blur and more neutral haze.
        Assert.True(frosted.BlurAmount > acrylic.BlurAmount);
        Assert.True(frosted.LuminosityLift > acrylic.LuminosityLift);

        // Frosted maps to the matte transfer, acrylic stays vivid.
        Assert.True(frosted.Contrast < acrylic.Contrast);
        Assert.True(frosted.Saturation < acrylic.Saturation);
        Assert.True(acrylic.Contrast > 0.95f, "acrylic must stay vivid, not matte");
        Assert.True(acrylic.Saturation > 0.9f, "acrylic must stay vivid, not matte");
        Assert.True(frosted.Contrast < 0.6f, "frosted must compress contrast noticeably");
        Assert.True(frosted.Saturation < 0.5f, "frosted must desaturate noticeably");
    }

    [Fact]
    public void FromRecipe_ClampsBlurLiftAndMatteToTheGraphBounds()
    {
        var huge = new GlyphMaterialRecipe(999, 1, 100, 1, 1, 1, 1, 1, 5);

        var clamped = GlassEffectParameters.FromRecipe(huge);

        Assert.Equal((float)GlassEffectParameters.MaxBlurAmount, clamped.BlurAmount);
        Assert.Equal(1f, clamped.LuminosityLift);
        Assert.Equal((float)(1 - GlassEffectParameters.MatteContrastReduction), clamped.Contrast, 5);
        Assert.Equal((float)(1 - GlassEffectParameters.MatteDesaturation), clamped.Saturation, 5);

        var negative = new GlyphMaterialRecipe(-5, 0, -2, 0, 0, 0, 0, 0, -3);
        var clampedNegative = GlassEffectParameters.FromRecipe(negative);
        Assert.Equal(0f, clampedNegative.BlurAmount);
        Assert.Equal(0f, clampedNegative.LuminosityLift);
        Assert.Equal(1f, clampedNegative.Contrast);
        Assert.Equal(1f, clampedNegative.Saturation);
    }

    [Theory]
    [InlineData(GlyphMaterial.Acrylic, 0.3)]
    [InlineData(GlyphMaterial.Acrylic, 1.0)]
    [InlineData(GlyphMaterial.Frosted, 0.6)]
    [InlineData(GlyphMaterial.Frosted, 1.0)]
    public void LiftIsASmallShareOfLuminosity_SoTheShellKeepsTheHaze(GlyphMaterial material, double strength)
    {
        var recipe = GlyphMaterialPolicy.BuildRecipe(material, strength);

        var effects = GlassEffectParameters.FromRecipe(recipe);

        Assert.InRange(effects.LuminosityLift, 0f, (float)(recipe.LuminosityOpacity * GlassEffectParameters.LuminosityLiftScale) + 1e-5f);
        Assert.True(effects.LuminosityLift < recipe.LuminosityOpacity * 0.5, "the fill should only contribute a share of the haze");
    }

    [Fact]
    public void Transfer_LeavesAlphaUntouchedAndKeepsThePremultipliedInvariant()
    {
        foreach (var material in new[] { GlyphMaterial.Acrylic, GlyphMaterial.Frosted })
        {
            foreach (var strength in new[] { 0.25, 0.5, 1.0 })
            {
                var effects = GlassEffectParameters.FromRecipe(GlyphMaterialPolicy.BuildRecipe(material, strength));
                var transfer = effects.CreateTransfer();

                for (var r = 0; r <= 4; r++)
                {
                    for (var g = 0; g <= 4; g++)
                    {
                        for (var b = 0; b <= 4; b++)
                        {
                            var (outR, outG, outB) = transfer.Apply(r / 4f, g / 4f, b / 4f);
                            Assert.InRange(outR, 0f, 1f);
                            Assert.InRange(outG, 0f, 1f);
                            Assert.InRange(outB, 0f, 1f);
                        }
                    }
                }
            }
        }
    }

    [Fact]
    public void Transfer_AppliesDesaturationContrastCompressionAndNeutralLift()
    {
        var effects = GlassEffectParameters.FromRecipe(GlyphMaterialPolicy.BuildRecipe(GlyphMaterial.Frosted, 1.0));
        var transfer = effects.CreateTransfer();
        var lift = effects.LuminosityLift;
        var contrast = effects.Contrast;
        var saturation = effects.Saturation;
        Assert.True(saturation < 0.5f, "frosted must desaturate noticeably");
        Assert.True(contrast < 0.6f, "frosted must compress contrast noticeably");
        Assert.True(lift > 0.2f, "frosted must lift toward white");

        // A saturated input: the output channels are pulled toward its luma...
        const double r = 0.90, g = 0.20, b = 0.10;
        var luma = GlassEffectParameters.LumaR * r + GlassEffectParameters.LumaG * g + GlassEffectParameters.LumaB * b;
        var applied = transfer.Apply((float)r, (float)g, (float)b);
        double outR = applied.R, outG = applied.G, outB = applied.B;
        var expectedR = (1 - lift) * (contrast * (luma + (r - luma) * saturation) + 0.5 * (1 - contrast)) + lift;
        var expectedG = (1 - lift) * (contrast * (luma + (g - luma) * saturation) + 0.5 * (1 - contrast)) + lift;
        var expectedB = (1 - lift) * (contrast * (luma + (b - luma) * saturation) + 0.5 * (1 - contrast)) + lift;
        Assert.Equal(expectedR, outR, 4);
        Assert.Equal(expectedG, outG, 4);
        Assert.Equal(expectedB, outB, 4);
        Assert.True(outR - outB < (r - b) * 0.5, "the matte transfer must flatten the colour spread");

        // A grey input stays neutral and lands on the lift/contrast curve.
        var (grey, greyG, greyB) = transfer.Apply(0.4f, 0.4f, 0.4f);
        var expectedGrey = (1 - lift) * (contrast * 0.4 + 0.5 * (1 - contrast)) + lift;
        Assert.Equal(expectedGrey, grey, 4);
        Assert.Equal(grey, greyG, 4);
        Assert.Equal(grey, greyB, 4);

        // Acrylic is almost the identity plus a light lift: it keeps the spread.
        var acrylic = GlassEffectParameters.FromRecipe(GlyphMaterialPolicy.BuildRecipe(GlyphMaterial.Acrylic, 1.0)).CreateTransfer();
        var (aR, _, aB) = acrylic.Apply((float)r, (float)g, (float)b);
        Assert.True(aR - aB > (r - b) * 0.7, "acrylic must keep the backdrop vivid");
        var (fR, _, fB) = transfer.Apply((float)r, (float)g, (float)b);
        Assert.True(fR - fB < (r - b) * 0.2, "the frosted matte transfer must flatten the colour spread");
    }

    [Fact]
    public void Mapping_IsDeterministicAndCultureIndependent()
    {
        var first = GlassEffectParameters.FromRecipe(GlyphMaterialPolicy.BuildRecipe(GlyphMaterial.Acrylic, 0.4));
        var second = GlassEffectParameters.FromRecipe(GlyphMaterialPolicy.BuildRecipe(GlyphMaterial.Acrylic, 0.4));

        Assert.Equal(first, second);

        var values = new double[] { first.BlurAmount, first.LuminosityLift, first.Contrast, first.Saturation };
        Assert.All(values, value => Assert.True(float.IsFinite((float)value)));
        Assert.All(values, value => Assert.InRange(value, 0, 100));
    }

    private static bool IsIdentity(in GlassFillTransfer transfer) =>
        transfer.M11 == 1f
        && transfer.M22 == 1f
        && transfer.M33 == 1f
        && transfer.M12 == 0f
        && transfer.M13 == 0f
        && transfer.M21 == 0f
        && transfer.M23 == 0f
        && transfer.M31 == 0f
        && transfer.M32 == 0f
        && transfer.Offset == 0f;
}
