using FloatingLyrics.App.Overlay.Rendering;
using FloatingLyrics.Core.Config;
using FloatingLyrics.Core.Materials;

namespace FloatingLyrics.App.Tests.Overlay;

/// <summary>
/// The fill graph of the neutral glass fill (ADR-0014, ticket #46): the single
/// Core recipe → effect mapping (<see cref="GlassEffectParameters"/>) and its
/// plain affine transfer, consumed unchanged by the Win2D colour matrix without
/// re-applying the recipe tint colour (the per-glyph tint, highlight, edge
/// refraction, dispersion and grain live in the shell overlay).
/// </summary>
public class GlassFillEffectTests
{
    [Fact]
    public void ZeroRecipe_MapsToNoBlurNoLiftAndTheIdentityTransfer()
    {
        var plan = GlassEffectParameters.FromRecipe(GlyphMaterialRecipe.None);

        Assert.Equal(0f, plan.BlurAmount);
        Assert.Equal(0f, plan.LuminosityLift);
        Assert.Equal(1f, plan.Contrast);
        Assert.Equal(1f, plan.Saturation);

        var transfer = plan.CreateTransfer();
        AssertTransferIsIdentity(transfer);
    }

    [Fact]
    public void FrostedHasHeavierBlurAndMatteThanAcrylic_AndFullStrengthIsStrongerThanHalf()
    {
        var acrylicHalf = FillPlan(GlyphMaterial.Acrylic, 0.5);
        var acrylicFull = FillPlan(GlyphMaterial.Acrylic, 1.0);
        var frostedHalf = FillPlan(GlyphMaterial.Frosted, 0.5);
        var frostedFull = FillPlan(GlyphMaterial.Frosted, 1.0);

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
    public void ColorMatrix_LeavesAlphaUntouchedAndKeepsThePremultipliedInvariant()
    {
        foreach (var material in new[] { GlyphMaterial.Acrylic, GlyphMaterial.Frosted })
        {
            foreach (var strength in new[] { 0.25, 0.5, 1.0 })
            {
                var plan = FillPlan(material, strength);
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

    private static GlassEffectParameters FillPlan(GlyphMaterial material, double strength) =>
        GlassEffectParameters.FromRecipe(GlyphMaterialPolicy.BuildRecipe(material, strength));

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
