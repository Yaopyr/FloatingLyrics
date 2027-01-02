using FloatingLyrics.App.Overlay.Rendering;
using FloatingLyrics.Core.Config;
using FloatingLyrics.Core.Materials;

namespace FloatingLyrics.App.Tests.Overlay;

/// <summary>
/// Pure mapping from a material recipe to the neutral Win2D fill effect graph
/// (ADR-0014, ticket #46): the fill carries the extra Gaussian blur, the
/// neutral luminosity lift and the frosted matte transfer (desaturation plus
/// contrast compression), stays bounded, and never re-applies the recipe tint
/// colour (the per-glyph tint, highlight, edge refraction, dispersion and grain
/// live in the shell overlay).
/// </summary>
public class GlassFillEffectTests
{
    [Fact]
    public void ZeroRecipe_MapsToNoBlurNoLiftAndTheIdentityTransfer()
    {
        var plan = GlassFillEffectPlan.FromRecipe(GlyphMaterialRecipe.None);

        Assert.Equal(0f, plan.BlurAmount);
        Assert.Equal(0f, plan.LuminosityLift);
        Assert.Equal(1f, plan.Contrast);
        Assert.Equal(1f, plan.Saturation);

        var transfer = plan.CreateTransfer();
        AssertTransferIsIdentity(transfer);
    }

    [Fact]
    public void FromRecipe_UsesBlurLuminosityAndMatteFromEffectParameters()
    {
        var recipe = GlyphMaterialPolicy.BuildRecipe(GlyphMaterial.Frosted, 0.5);
        var parameters = GlassEffectParameters.FromRecipe(recipe);

        var plan = GlassFillEffectPlan.FromRecipe(recipe);

        Assert.Equal((float)parameters.BlurAmount, plan.BlurAmount, 4);
        Assert.Equal((float)(parameters.LuminosityOpacity * GlassFillEffectPlan.LuminosityLiftScale), plan.LuminosityLift, 4);
        Assert.Equal((float)(1 - GlassFillEffectPlan.MatteContrastReduction * parameters.Matte), plan.Contrast, 4);
        Assert.Equal((float)(1 - GlassFillEffectPlan.MatteDesaturation * parameters.Matte), plan.Saturation, 4);
    }

    [Fact]
    public void FrostedHasHeavierBlurLiftAndMatteThanAcrylic_AndFullStrengthIsStrongerThanHalf()
    {
        var acrylicHalf = GlassFillEffectPlan.FromRecipe(GlyphMaterialPolicy.BuildRecipe(GlyphMaterial.Acrylic, 0.5));
        var acrylicFull = GlassFillEffectPlan.FromRecipe(GlyphMaterialPolicy.BuildRecipe(GlyphMaterial.Acrylic, 1.0));
        var frostedHalf = GlassFillEffectPlan.FromRecipe(GlyphMaterialPolicy.BuildRecipe(GlyphMaterial.Frosted, 0.5));
        var frostedFull = GlassFillEffectPlan.FromRecipe(GlyphMaterialPolicy.BuildRecipe(GlyphMaterial.Frosted, 1.0));

        // Frosted blurs much harder and carries the matte transfer.
        Assert.True(frostedFull.BlurAmount >= acrylicFull.BlurAmount * 4);
        Assert.True(frostedHalf.BlurAmount > acrylicHalf.BlurAmount * 4);
        Assert.True(frostedFull.Contrast < acrylicFull.Contrast);
        Assert.True(frostedFull.Saturation < acrylicFull.Saturation);
        Assert.True(acrylicFull.Contrast > 0.95f, "acrylic must stay vivid, not matte");
        Assert.True(acrylicFull.Saturation > 0.9f, "acrylic must stay vivid, not matte");

        // Strength is monotonic for both materials.
        Assert.True(acrylicFull.BlurAmount > acrylicHalf.BlurAmount);
        Assert.True(acrylicFull.LuminosityLift > acrylicHalf.LuminosityLift);
        Assert.True(acrylicFull.Contrast < acrylicHalf.Contrast);
        Assert.True(acrylicFull.Saturation < acrylicHalf.Saturation);
        Assert.True(frostedFull.BlurAmount > frostedHalf.BlurAmount);
        Assert.True(frostedFull.LuminosityLift > frostedHalf.LuminosityLift);
        Assert.True(frostedFull.Contrast < frostedHalf.Contrast);
        Assert.True(frostedFull.Saturation < frostedHalf.Saturation);
    }

    [Fact]
    public void FromParameters_ClampsBlurLiftAndMatteToTheGraphBounds()
    {
        var huge = new GlassEffectParameters(
            BlurAmount: 999,
            TintOpacity: 1,
            LuminosityOpacity: 100,
            HighlightOpacity: 1,
            RefractionStrength: 1,
            DispersionStrength: 1,
            NoiseOpacity: 1,
            SurfaceOpacity: 1,
            Matte: 5);

        var plan = GlassFillEffectPlan.FromParameters(huge);

        Assert.Equal((float)GlassFillEffectPlan.MaxBlurAmount, plan.BlurAmount);
        Assert.Equal(1f, plan.LuminosityLift);
        Assert.Equal((float)(1 - GlassFillEffectPlan.MatteContrastReduction), plan.Contrast, 4);
        Assert.Equal((float)(1 - GlassFillEffectPlan.MatteDesaturation), plan.Saturation, 4);

        var negative = huge with { BlurAmount = -5, LuminosityOpacity = -2, Matte = -3 };
        var clamped = GlassFillEffectPlan.FromParameters(negative);
        Assert.Equal(0f, clamped.BlurAmount);
        Assert.Equal(0f, clamped.LuminosityLift);
        Assert.Equal(1f, clamped.Contrast);
        Assert.Equal(1f, clamped.Saturation);
    }

    [Theory]
    [InlineData(GlyphMaterial.Acrylic, 0.3)]
    [InlineData(GlyphMaterial.Acrylic, 1.0)]
    [InlineData(GlyphMaterial.Frosted, 0.6)]
    [InlineData(GlyphMaterial.Frosted, 1.0)]
    public void FromRecipe_LiftIsASmallShareOfLuminosity_SoTheShellKeepsTheHaze(GlyphMaterial material, double strength)
    {
        var recipe = GlyphMaterialPolicy.BuildRecipe(material, strength);

        var plan = GlassFillEffectPlan.FromRecipe(recipe);

        Assert.InRange(plan.LuminosityLift, 0f, (float)(recipe.LuminosityOpacity * GlassFillEffectPlan.LuminosityLiftScale) + 1e-5f);
        Assert.True(plan.LuminosityLift < recipe.LuminosityOpacity * 0.5, "the fill should only contribute a share of the haze");
    }

    [Fact]
    public void ColorMatrix_LeavesAlphaUntouchedAndKeepsThePremultipliedInvariant()
    {
        foreach (var material in new[] { GlyphMaterial.Acrylic, GlyphMaterial.Frosted })
        {
            foreach (var strength in new[] { 0.25, 0.5, 1.0 })
            {
                var plan = GlassFillEffectPlan.FromRecipe(GlyphMaterialPolicy.BuildRecipe(material, strength));
                var transfer = plan.CreateTransfer();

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
    public void ColorMatrix_AppliesDesaturationContrastCompressionAndNeutralLift()
    {
        var plan = GlassFillEffectPlan.FromRecipe(GlyphMaterialPolicy.BuildRecipe(GlyphMaterial.Frosted, 1.0));
        var transfer = plan.CreateTransfer();
        var lift = plan.LuminosityLift;
        var contrast = plan.Contrast;
        var saturation = plan.Saturation;
        Assert.True(saturation < 0.5f, "frosted must desaturate noticeably");
        Assert.True(contrast < 0.6f, "frosted must compress contrast noticeably");
        Assert.True(lift > 0.2f, "frosted must lift toward white");

        // A saturated input: the output channels are pulled toward its luma...
        const double r = 0.90, g = 0.20, b = 0.10;
        var luma = GlassFillEffectPlan.LumaR * r + GlassFillEffectPlan.LumaG * g + GlassFillEffectPlan.LumaB * b;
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
        var acrylic = GlassFillEffectPlan.FromRecipe(GlyphMaterialPolicy.BuildRecipe(GlyphMaterial.Acrylic, 1.0)).CreateTransfer();
        var (aR, _, aB) = acrylic.Apply((float)r, (float)g, (float)b);
        Assert.True(aR - aB > (r - b) * 0.7, "acrylic must keep the backdrop vivid");
        var (fR, _, fB) = transfer.Apply((float)r, (float)g, (float)b);
        Assert.True(fR - fB < (r - b) * 0.2, "the frosted matte transfer must flatten the colour spread");
    }

    private static void AssertTransferIsIdentity(in GlassFillTransfer t)
    {
        Assert.Equal(1f, t.M11);
        Assert.Equal(1f, t.M22);
        Assert.Equal(1f, t.M33);
        foreach (var value in new[]
                 {
                     t.M12, t.M13, t.M21, t.M23, t.M31, t.M32, t.Offset,
                 })
        {
            Assert.Equal(0f, value);
        }
    }
}
