using System.Globalization;
using FloatingLyrics.Core.Config;
using FloatingLyrics.Core.Materials;

namespace FloatingLyrics.Core.Tests.Materials;

/// <summary>
/// The pure glyph material policy (ADR-0014): Standard or zero strength stays
/// Standard, complete runtime capabilities select real glass, any missing
/// capability falls back to the clean material fallback, acrylic and frosted
/// carry clearly different recipes, every recipe dimension grows monotonically
/// with strength and 100% has no readability floor.
/// </summary>
public class GlyphMaterialPolicyTests
{
    [Fact]
    public void StandardMaterial_StaysStandardWithNoRecipe_WhateverTheCapabilities()
    {
        var resolution = GlyphMaterialPolicy.Resolve(GlyphMaterial.Standard, 0.8, GlyphMaterialCapabilities.GlassReady);

        Assert.Equal(GlyphRenderMode.Standard, resolution.RenderMode);
        Assert.True(resolution.IsStandard);
        Assert.False(resolution.IsGlass);
        Assert.False(resolution.IsFallback);
        Assert.Equal(GlyphMaterial.Standard, resolution.Material);
        Assert.Equal(0.8, resolution.Strength);
        Assert.Equal(GlyphMaterialRecipe.None, resolution.Recipe);
    }

    [Theory]
    [InlineData(GlyphMaterial.Acrylic)]
    [InlineData(GlyphMaterial.Frosted)]
    public void ZeroStrength_StaysStandardWithNoRecipe_EvenWhenGlassIsReady(GlyphMaterial material)
    {
        var resolution = GlyphMaterialPolicy.Resolve(material, 0, GlyphMaterialCapabilities.GlassReady);

        Assert.Equal(GlyphRenderMode.Standard, resolution.RenderMode);
        Assert.Equal(material, resolution.Material);
        Assert.Equal(0, resolution.Strength);
        Assert.Equal(GlyphMaterialRecipe.None, resolution.Recipe);
    }

    [Fact]
    public void NegativeStrength_ClampsToZeroAndStandard()
    {
        var resolution = GlyphMaterialPolicy.Resolve(GlyphMaterial.Acrylic, -0.4, GlyphMaterialCapabilities.GlassReady);

        Assert.Equal(GlyphRenderMode.Standard, resolution.RenderMode);
        Assert.Equal(0, resolution.Strength);
        Assert.Equal(GlyphMaterialRecipe.None, resolution.Recipe);
    }

    [Fact]
    public void StrengthAboveOne_ClampsToOne()
    {
        var resolution = GlyphMaterialPolicy.Resolve(GlyphMaterial.Acrylic, 2.5, GlyphMaterialCapabilities.GlassReady);

        Assert.Equal(GlyphRenderMode.Glass, resolution.RenderMode);
        Assert.Equal(1, resolution.Strength);
        Assert.Equal(GlyphMaterialPolicy.BuildRecipe(GlyphMaterial.Acrylic, 1), resolution.Recipe);
    }

    [Fact]
    public void NonFiniteStrength_ClampsOrFallsBackToTheDefault()
    {
        Assert.Equal(
            1,
            GlyphMaterialPolicy.Resolve(GlyphMaterial.Acrylic, double.PositiveInfinity, GlyphMaterialCapabilities.GlassReady).Strength);
        Assert.Equal(
            0,
            GlyphMaterialPolicy.Resolve(GlyphMaterial.Acrylic, double.NegativeInfinity, GlyphMaterialCapabilities.GlassReady).Strength);

        var nan = GlyphMaterialPolicy.Resolve(GlyphMaterial.Acrylic, double.NaN, GlyphMaterialCapabilities.GlassReady);

        Assert.Equal(AppearanceConfig.DefaultMaterialStrength, nan.Strength);
        Assert.Equal(GlyphRenderMode.Glass, nan.RenderMode);
        Assert.Equal(
            GlyphMaterialPolicy.BuildRecipe(GlyphMaterial.Acrylic, AppearanceConfig.DefaultMaterialStrength),
            nan.Recipe);
    }

    [Fact]
    public void UndefinedMaterial_FallsBackToStandard()
    {
        var resolution = GlyphMaterialPolicy.Resolve((GlyphMaterial)99, 0.8, GlyphMaterialCapabilities.GlassReady);

        Assert.Equal(GlyphRenderMode.Standard, resolution.RenderMode);
        Assert.Equal(GlyphMaterial.Standard, resolution.Material);
        Assert.Equal(GlyphMaterialRecipe.None, resolution.Recipe);
        Assert.Equal(GlyphMaterialRecipe.None, GlyphMaterialPolicy.BuildRecipe((GlyphMaterial)99, 0.8));
    }

    [Fact]
    public void DefaultCapabilities_DoNotAllowRealGlass()
    {
        Assert.False(new GlyphMaterialCapabilities().CanUseRealGlass);
        Assert.False(GlyphMaterialCapabilities.Unavailable.CanUseRealGlass);
        Assert.True(GlyphMaterialCapabilities.GlassReady.CanUseRealGlass);
    }

    [Fact]
    public void CompleteCapabilities_ResolveToGlass()
    {
        var resolution = GlyphMaterialPolicy.Resolve(GlyphMaterial.Acrylic, 0.6, GlyphMaterialCapabilities.GlassReady);

        Assert.Equal(GlyphRenderMode.Glass, resolution.RenderMode);
        Assert.True(resolution.IsGlass);
        Assert.Equal(GlyphMaterial.Acrylic, resolution.Material);
        Assert.Equal(0.6, resolution.Strength);
        Assert.NotEqual(GlyphMaterialRecipe.None, resolution.Recipe);
        Assert.Equal(GlyphMaterialPolicy.BuildRecipe(GlyphMaterial.Acrylic, 0.6), resolution.Recipe);
    }

    [Fact]
    public void MissingCapability_FallsBackToMaterialFallback()
    {
        var variants = new (string Name, GlyphMaterialCapabilities Capabilities)[]
        {
            ("default", new GlyphMaterialCapabilities()),
            ("compositor", GlyphMaterialCapabilities.GlassReady with { GlassCompositorAvailable = false }),
            ("transparency", GlyphMaterialCapabilities.GlassReady with { TransparencyEffectsEnabled = false }),
            ("power saver", GlyphMaterialCapabilities.GlassReady with { PowerSaverEnabled = true }),
            ("high contrast", GlyphMaterialCapabilities.GlassReady with { HighContrastEnabled = true }),
            ("win2d activation", GlyphMaterialCapabilities.GlassReady with { Win2DActivationReady = false }),
            ("self extract", GlyphMaterialCapabilities.GlassReady with { SelfExtractReady = false }),
            ("canvas device", GlyphMaterialCapabilities.GlassReady with { CanvasDeviceReady = false }),
        };

        foreach (var (name, capabilities) in variants)
        {
            Assert.False(capabilities.CanUseRealGlass, name);

            var resolution = GlyphMaterialPolicy.Resolve(GlyphMaterial.Frosted, 0.7, capabilities);

            Assert.Equal(GlyphRenderMode.MaterialFallback, resolution.RenderMode);
            Assert.True(resolution.IsFallback);
            Assert.Equal(GlyphMaterial.Frosted, resolution.Material);
            Assert.Equal(GlyphMaterialPolicy.BuildRecipe(GlyphMaterial.Frosted, 0.7), resolution.Recipe);
        }
    }

    [Fact]
    public void NullCapabilities_FallBackToMaterialFallback()
    {
        var resolution = GlyphMaterialPolicy.Resolve(GlyphMaterial.Acrylic, 0.5);

        Assert.Equal(GlyphRenderMode.MaterialFallback, resolution.RenderMode);
        Assert.Equal(GlyphMaterialPolicy.BuildRecipe(GlyphMaterial.Acrylic, 0.5), resolution.Recipe);
    }

    [Fact]
    public void AcrylicAndFrostedRecipes_AreClearlyDistinct()
    {
        var acrylic = GlyphMaterialPolicy.BuildRecipe(GlyphMaterial.Acrylic, 1);
        var frosted = GlyphMaterialPolicy.BuildRecipe(GlyphMaterial.Frosted, 1);

        Assert.NotEqual(acrylic, frosted);

        // Frosted blurs harder and carries more matte tint/haze (lower contrast).
        Assert.True(frosted.BlurAmount > acrylic.BlurAmount);
        Assert.True(frosted.TintOpacity > acrylic.TintOpacity);
        Assert.True(frosted.LuminosityOpacity > acrylic.LuminosityOpacity);

        // Acrylic has the clear-coat sheen, edge refraction/dispersion and is
        // more translucent than frosted.
        Assert.True(acrylic.SpecularHighlight > frosted.SpecularHighlight * 4);
        Assert.True(acrylic.EdgeRefraction > frosted.EdgeRefraction * 3);
        Assert.True(acrylic.Dispersion > frosted.Dispersion * 3);
        Assert.True(acrylic.Translucency > frosted.Translucency);
        Assert.True(acrylic.NoiseOpacity > frosted.NoiseOpacity);

        // Frosted flattens the blurred backdrop into a matte low-contrast
        // surface; acrylic keeps it vivid (almost no matte).
        Assert.True(frosted.Matte > acrylic.Matte * 4);
        Assert.True(frosted.Matte >= 0.9);
        Assert.True(acrylic.Matte <= 0.15);

        // The heavier frosted blur supplement is a real multiple of acrylic's.
        Assert.True(frosted.BlurAmount >= acrylic.BlurAmount * 4);

        // Frosted is the milky material: high tint and high haze.
        Assert.True(frosted.TintOpacity >= 0.7);
        Assert.True(frosted.LuminosityOpacity >= 0.85);
    }

    [Theory]
    [InlineData(GlyphMaterial.Acrylic)]
    [InlineData(GlyphMaterial.Frosted)]
    public void Recipe_GrowsMonotonicallyWithStrength(GlyphMaterial material)
    {
        double[] strengths = [0, 0.01, 0.25, 0.5, 0.75, 1.0];
        var previous = GlyphMaterialRecipe.None;
        for (var index = 0; index < strengths.Length; index++)
        {
            var recipe = GlyphMaterialPolicy.BuildRecipe(material, strengths[index]);

            if (index == 0)
            {
                Assert.Equal(GlyphMaterialRecipe.None, recipe);
            }
            else
            {
                AssertStrictlyGreater(recipe, previous, strengths[index]);
            }

            previous = recipe;
        }
    }

    [Theory]
    [InlineData(GlyphMaterial.Acrylic)]
    [InlineData(GlyphMaterial.Frosted)]
    public void FullStrength_AllowsHighTransparencyWithNoReadabilityFloor(GlyphMaterial material)
    {
        var recipe = GlyphMaterialPolicy.BuildRecipe(material, 1);
        var half = GlyphMaterialPolicy.BuildRecipe(material, 0.5);

        // 100% may leave the fallback fill far below opaque; nothing enforces a floor.
        Assert.True(recipe.Translucency > half.Translucency);
        Assert.InRange(recipe.Translucency, 0.5, 1.0);
        Assert.True(1 - recipe.Translucency < 0.5, "100% must be allowed to be highly transparent.");

        // The glass dimensions stay normalised fractions.
        Assert.InRange(recipe.TintOpacity, 0, 1);
        Assert.InRange(recipe.LuminosityOpacity, 0, 1);
        Assert.InRange(recipe.SpecularHighlight, 0, 1);
        Assert.InRange(recipe.EdgeRefraction, 0, 1);
        Assert.InRange(recipe.Dispersion, 0, 1);
        Assert.InRange(recipe.NoiseOpacity, 0, 0.1);
        Assert.InRange(recipe.Translucency, 0, 1);
        Assert.InRange(recipe.Matte, 0, 1);
    }

    [Fact]
    public void RecipeAndResolution_AreDeterministicAndCultureIndependent()
    {
        var originalCulture = CultureInfo.CurrentCulture;
        var originalUiCulture = CultureInfo.CurrentUICulture;
        try
        {
            var baselineRecipe = GlyphMaterialPolicy.BuildRecipe(GlyphMaterial.Acrylic, 0.37);
            var baselineResolution = GlyphMaterialPolicy.Resolve(
                GlyphMaterial.Frosted,
                0.37,
                GlyphMaterialCapabilities.GlassReady);

            foreach (var name in new[] { "tr-TR", "de-DE", "ar-SA", "zh-CN", "en-US" })
            {
                var culture = CultureInfo.GetCultureInfo(name);
                CultureInfo.CurrentCulture = culture;
                CultureInfo.CurrentUICulture = culture;

                Assert.Equal(baselineRecipe, GlyphMaterialPolicy.BuildRecipe(GlyphMaterial.Acrylic, 0.37));
                Assert.Equal(
                    baselineResolution,
                    GlyphMaterialPolicy.Resolve(GlyphMaterial.Frosted, 0.37, GlyphMaterialCapabilities.GlassReady));
            }
        }
        finally
        {
            CultureInfo.CurrentCulture = originalCulture;
            CultureInfo.CurrentUICulture = originalUiCulture;
        }
    }

    [Theory]
    [InlineData(GlyphMaterial.Acrylic)]
    [InlineData(GlyphMaterial.Frosted)]
    public void DefaultFiftyPercent_IsHalfTheFullRecipeForEveryDimension(GlyphMaterial material)
    {
        var full = GlyphMaterialPolicy.BuildRecipe(material, 1);
        var half = GlyphMaterialPolicy.BuildRecipe(material, AppearanceConfig.DefaultMaterialStrength);

        Assert.Equal(0.5, AppearanceConfig.DefaultMaterialStrength);
        Assert.Equal(full.BlurAmount * 0.5, half.BlurAmount, 10);
        Assert.Equal(full.TintOpacity * 0.5, half.TintOpacity, 10);
        Assert.Equal(full.LuminosityOpacity * 0.5, half.LuminosityOpacity, 10);
        Assert.Equal(full.SpecularHighlight * 0.5, half.SpecularHighlight, 10);
        Assert.Equal(full.EdgeRefraction * 0.5, half.EdgeRefraction, 10);
        Assert.Equal(full.Dispersion * 0.5, half.Dispersion, 10);
        Assert.Equal(full.NoiseOpacity * 0.5, half.NoiseOpacity, 10);
        Assert.Equal(full.Translucency * 0.5, half.Translucency, 10);
        Assert.Equal(full.Matte * 0.5, half.Matte, 10);
    }

    private static void AssertStrictlyGreater(GlyphMaterialRecipe current, GlyphMaterialRecipe previous, double strength)
    {
        Assert.True(current.BlurAmount > previous.BlurAmount, $"BlurAmount did not grow at strength {strength}.");
        Assert.True(current.TintOpacity > previous.TintOpacity, $"TintOpacity did not grow at strength {strength}.");
        Assert.True(current.LuminosityOpacity > previous.LuminosityOpacity, $"LuminosityOpacity did not grow at strength {strength}.");
        Assert.True(current.SpecularHighlight > previous.SpecularHighlight, $"SpecularHighlight did not grow at strength {strength}.");
        Assert.True(current.EdgeRefraction > previous.EdgeRefraction, $"EdgeRefraction did not grow at strength {strength}.");
        Assert.True(current.Dispersion > previous.Dispersion, $"Dispersion did not grow at strength {strength}.");
        Assert.True(current.NoiseOpacity > previous.NoiseOpacity, $"NoiseOpacity did not grow at strength {strength}.");
        Assert.True(current.Translucency > previous.Translucency, $"Translucency did not grow at strength {strength}.");
        Assert.True(current.Matte > previous.Matte, $"Matte did not grow at strength {strength}.");
    }
}
