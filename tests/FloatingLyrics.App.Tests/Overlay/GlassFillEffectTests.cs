using FloatingLyrics.App.Overlay.Rendering;
using FloatingLyrics.Core.Config;
using FloatingLyrics.Core.Materials;

namespace FloatingLyrics.App.Tests.Overlay;

/// <summary>
/// Pure mapping from a material recipe to the Win2D fill effect graph values
/// (ADR-0014): blur supplement and luminosity lift follow
/// <see cref="GlassEffectParameters.FromRecipe"/>, stay bounded, and the fill
/// never re-applies the recipe tint colour (the shell overlay carries tint,
/// haze and highlight).
/// </summary>
public class GlassFillEffectTests
{
    [Fact]
    public void ZeroRecipe_MapsToNoBlurAndNoLift()
    {
        var plan = GlassFillEffectPlan.FromRecipe(GlyphMaterialRecipe.None);

        Assert.Equal(0f, plan.BlurAmount);
        Assert.Equal(0f, plan.LuminosityLift);
    }

    [Fact]
    public void FromRecipe_UsesBlurAmountFromEffectParameters()
    {
        var recipe = GlyphMaterialPolicy.BuildRecipe(GlyphMaterial.Acrylic, 0.5);
        var parameters = GlassEffectParameters.FromRecipe(recipe);

        var plan = GlassFillEffectPlan.FromRecipe(recipe);

        Assert.Equal((float)parameters.BlurAmount, plan.BlurAmount, 4);
        Assert.Equal((float)(parameters.LuminosityOpacity * GlassFillEffectPlan.LuminosityLiftScale), plan.LuminosityLift, 4);
    }

    [Fact]
    public void FromRecipe_FrostedHasMoreBlurAndLiftThanAcrylic_AndFullStrengthIsStrongerThanHalf()
    {
        var acrylicHalf = GlassFillEffectPlan.FromRecipe(GlyphMaterialPolicy.BuildRecipe(GlyphMaterial.Acrylic, 0.5));
        var acrylicFull = GlassFillEffectPlan.FromRecipe(GlyphMaterialPolicy.BuildRecipe(GlyphMaterial.Acrylic, 1.0));
        var frostedFull = GlassFillEffectPlan.FromRecipe(GlyphMaterialPolicy.BuildRecipe(GlyphMaterial.Frosted, 1.0));

        Assert.True(frostedFull.BlurAmount > acrylicFull.BlurAmount);
        Assert.True(frostedFull.LuminosityLift > acrylicFull.LuminosityLift);
        Assert.True(acrylicFull.BlurAmount > acrylicHalf.BlurAmount);
        Assert.True(acrylicFull.LuminosityLift > acrylicHalf.LuminosityLift);
    }

    [Fact]
    public void FromParameters_ClampsBlurAndLiftToTheGraphBounds()
    {
        var huge = new GlassEffectParameters(
            BlurAmount: 999,
            TintOpacity: 1,
            LuminosityOpacity: 100,
            HighlightOpacity: 1,
            RefractionStrength: 1,
            DispersionStrength: 1,
            NoiseOpacity: 1,
            SurfaceOpacity: 1);

        var plan = GlassFillEffectPlan.FromParameters(huge);

        Assert.Equal((float)GlassFillEffectPlan.MaxBlurAmount, plan.BlurAmount);
        Assert.Equal(1f, plan.LuminosityLift);

        var negative = huge with { BlurAmount = -5, LuminosityOpacity = -2 };
        var clamped = GlassFillEffectPlan.FromParameters(negative);
        Assert.Equal(0f, clamped.BlurAmount);
        Assert.Equal(0f, clamped.LuminosityLift);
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
        Assert.True(plan.LuminosityLift < recipe.LuminosityOpacity * 0.25, "the fill should only contribute a small share of the haze");
    }
}
