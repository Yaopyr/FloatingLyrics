using FloatingLyrics.App.Overlay;
using FloatingLyrics.App.Overlay.Rendering;
using FloatingLyrics.Core.Config;
using FloatingLyrics.Core.Materials;

namespace FloatingLyrics.App.Tests.Overlay;

/// <summary>
/// The software snapshot the dust exit dissolves for a real-glass line
/// (ADR-0014): the exact last glass frame (fill mask + shell overlay) composited
/// over the representative translucent glyph-colour fill, premultiplied,
/// deterministic and directly consumable by <see cref="DustExit.Create"/> so a
/// glass line keeps the dust exit instead of silently swapping to fade.
/// </summary>
public class GlassDustSnapshotTests
{
    private const byte ColorR = 0x2E;
    private const byte ColorG = 0x86;
    private const byte ColorB = 0xC1;

    [Fact]
    public void Compose_TransparentMaskAndOverlay_IsFullyTransparent()
    {
        var (mask, overlay) = Transparent(8, 4);

        var snapshot = Compose(mask, overlay, 8, 4, GlyphMaterial.Acrylic, 1.0);

        Assert.All(snapshot, value => Assert.Equal(0, value));
    }

    [Fact]
    public void Compose_FillOnly_IsTheTranslucentHazeLiftedGlyphColour()
    {
        const int Width = 4;
        const int Height = 2;
        var (mask, overlay) = Transparent(Width, Height);
        FillMask(mask, Width, 0, 0, Width, Height, 255);

        var recipe = GlyphMaterialPolicy.BuildRecipe(GlyphMaterial.Acrylic, 1.0);
        var snapshot = Compose(mask, overlay, Width, Height, recipe);

        // The clean material-fallback fill opacity: 1 - Translucency (0.28), and
        // the same haze lift toward white the fallback tint uses.
        var fillOpacity = 1 - recipe.Translucency;
        var haze = recipe.LuminosityOpacity * GlyphBitmapCache.MaterialHazeWhiteMix;
        var straightR = ColorR / 255.0 + (1 - ColorR / 255.0) * haze;
        var straightG = ColorG / 255.0 + (1 - ColorG / 255.0) * haze;
        var straightB = ColorB / 255.0 + (1 - ColorB / 255.0) * haze;
        var expectedAlpha = (byte)Math.Round(fillOpacity * 255.0);

        for (var i = 0; i < Width * Height; i++)
        {
            var offset = i * 4;
            Assert.Equal(expectedAlpha, snapshot[offset + 3]);
            Assert.Equal((byte)Math.Round(straightB * fillOpacity * 255.0), snapshot[offset]);
            Assert.Equal((byte)Math.Round(straightG * fillOpacity * 255.0), snapshot[offset + 1]);
            Assert.Equal((byte)Math.Round(straightR * fillOpacity * 255.0), snapshot[offset + 2]);
        }

        // Frosted is the milky material: denser fill (0.45) lifted further toward
        // white, so the dust snapshot keeps acrylic and frosted distinct too.
        var frosted = GlyphMaterialPolicy.BuildRecipe(GlyphMaterial.Frosted, 1.0);
        var frostedSnapshot = Compose(mask, overlay, Width, Height, frosted);
        Assert.True(frostedSnapshot[3] > expectedAlpha, "Expected the frosted fill to be denser than acrylic.");
        var acrylicSpread = snapshot[2] - snapshot[0];
        var frostedSpread = frostedSnapshot[2] - frostedSnapshot[0];
        Assert.True(frostedSpread < acrylicSpread, $"Expected frosted to be whiter: spread {frostedSpread} vs {acrylicSpread}.");
        Assert.True(frostedSnapshot[2] > snapshot[2], "Expected the frosted fill to be lifted toward white.");
    }

    [Fact]
    public void Compose_OverlaySitsAboveTheFill_AndStrokeOrGlowOutsideTheMaskSurvives()
    {
        const int Width = 2;
        const int Height = 1;
        var (mask, overlay) = Transparent(Width, Height);
        // Pixel 0: fill + a semi-transparent overlay; pixel 1: overlay only.
        FillMask(mask, Width, 0, 0, 1, 1, 255);
        SetPixel(overlay, Width, 0, 0, 120, 60, 30, 128); // premultiplied BGRA
        SetPixel(overlay, Width, 1, 0, 10, 20, 30, 40);

        var recipe = GlyphMaterialPolicy.BuildRecipe(GlyphMaterial.Acrylic, 1.0);
        var snapshot = Compose(mask, overlay, Width, Height, recipe);

        // Outside the fill mask the shell overlay (outer stroke / glow) is
        // copied through unchanged, so the dust particles keep the stroke/glow.
        Assert.Equal(10, snapshot[4]);
        Assert.Equal(20, snapshot[5]);
        Assert.Equal(30, snapshot[6]);
        Assert.Equal(40, snapshot[7]);

        // Inside the fill the shell overlay is composited over the fill:
        // out = overlay + fill * (1 - overlayAlpha), premultiplied.
        var fillOpacity = 1 - recipe.Translucency;
        var haze = recipe.LuminosityOpacity * GlyphBitmapCache.MaterialHazeWhiteMix;
        var straightR = ColorR / 255.0 + (1 - ColorR / 255.0) * haze;
        var straightG = ColorG / 255.0 + (1 - ColorG / 255.0) * haze;
        var straightB = ColorB / 255.0 + (1 - ColorB / 255.0) * haze;
        var overlayAlpha = 128 / 255.0;
        var remain = 1 - overlayAlpha;
        var outA = overlayAlpha + fillOpacity * remain;
        Assert.Equal((byte)Math.Round(outA * 255.0), snapshot[3]);
        Assert.InRange(Math.Abs(snapshot[0] - Math.Round((120 / 255.0 + straightB * fillOpacity * remain) * 255.0)), 0, 1);
        Assert.InRange(Math.Abs(snapshot[1] - Math.Round((60 / 255.0 + straightG * fillOpacity * remain) * 255.0)), 0, 1);
        Assert.InRange(Math.Abs(snapshot[2] - Math.Round((30 / 255.0 + straightR * fillOpacity * remain) * 255.0)), 0, 1);
        Assert.True(snapshot[0] <= snapshot[3] && snapshot[1] <= snapshot[3] && snapshot[2] <= snapshot[3]);
    }

    [Theory]
    [InlineData(GlyphMaterial.Acrylic, 0.5)]
    [InlineData(GlyphMaterial.Acrylic, 1.0)]
    [InlineData(GlyphMaterial.Frosted, 0.5)]
    [InlineData(GlyphMaterial.Frosted, 1.0)]
    public void Compose_IsPremultipliedDeterministicAndBounded(GlyphMaterial material, double strength)
    {
        const int Width = 24;
        const int Height = 16;
        var (mask, overlay) = Transparent(Width, Height);
        var random = new Random(20270102);
        for (var y = 0; y < Height; y++)
        {
            for (var x = 0; x < Width; x++)
            {
                var coverage = Math.Max(0, 1 - Math.Abs(x - 12) / 8.0) * Math.Max(0, 1 - Math.Abs(y - 8) / 5.0);
                mask[(y * Width + x) * 4 + 3] = (byte)Math.Round(Math.Clamp(coverage, 0, 1) * 255);
                var alpha = random.Next(0, 256);
                var offset = (y * Width + x) * 4;
                overlay[offset] = (byte)random.Next(0, alpha + 1);
                overlay[offset + 1] = (byte)random.Next(0, alpha + 1);
                overlay[offset + 2] = (byte)random.Next(0, alpha + 1);
                overlay[offset + 3] = (byte)alpha;
            }
        }

        var recipe = GlyphMaterialPolicy.BuildRecipe(material, strength);
        var first = Compose(mask, overlay, Width, Height, recipe);
        var second = Compose(mask, overlay, Width, Height, recipe);

        Assert.Equal(first, second);
        for (var i = 0; i < first.Length; i += 4)
        {
            var alpha = first[i + 3];
            Assert.True(
                first[i] <= alpha && first[i + 1] <= alpha && first[i + 2] <= alpha,
                $"Snapshot pixel {i / 4} is not premultiplied: B={first[i]} G={first[i + 1]} R={first[i + 2]} A={alpha}.");
        }
    }

    [Fact]
    public void Compose_RejectsBuffersSmallerThanTheirPixelSize()
    {
        var (mask, overlay) = Transparent(4, 4);
        var recipe = GlyphMaterialRecipe.None;

        Assert.Throws<ArgumentException>(() => GlassDustSnapshot.Compose(mask.AsSpan(0, 8), 16, overlay, 16, 4, 4, recipe, 255, 255, 255));
        Assert.Throws<ArgumentException>(() => GlassDustSnapshot.Compose(mask, 16, overlay.AsSpan(0, 8), 16, 4, 4, recipe, 255, 255, 255));
        Assert.Throws<ArgumentOutOfRangeException>(() => GlassDustSnapshot.Compose(mask, 8, overlay, 8, 4, 4, recipe, 255, 255, 255));
    }

    [Fact]
    public void ComposedSnapshot_FeedsTheDustExit_WithInkBoundsAndPerCharacterParticles()
    {
        // A 16x8 glass line: fill mask on the left half, shell stroke/glow on
        // the right half (outside the fill), exactly like a real glass frame.
        const int Width = 16;
        const int Height = 8;
        var (mask, overlay) = Transparent(Width, Height);
        FillMask(mask, Width, 2, 1, 6, 6, 255);
        for (var y = 1; y < 7; y++)
        {
            for (var x = 10; x < 14; x++)
            {
                SetPixel(overlay, Width, x, y, 20, 30, 200, 160);
            }
        }

        var recipe = GlyphMaterialPolicy.BuildRecipe(GlyphMaterial.Acrylic, 0.6);
        var snapshot = Compose(mask, overlay, Width, Height, recipe);

        using var dust = DustExit.Create(
            snapshot,
            Width,
            Height,
            dpr: 1,
            paddingPixels: 2,
            seed: 17,
            glyphWidths: [8.0, 8.0]);

        Assert.True(dust.ParticleCount > 0, "Expected dust particles from the composed glass snapshot.");
        // Ink spans both glyph halves (left fill, right stroke/glow): the
        // per-character mapping must have assigned particles to glyph 1.
        Assert.Contains(
            Enumerable.Range(0, dust.ParticleCount),
            index => dust.GetParticleGlyphIndex(index) > 0);
        // The ink bounding box (x 2..14, y 1..7) is cropped out of the 16x8
        // frame; the crop padding keeps the 2 px margin around it.
        // The ink bounding box snaps to dust blocks (2 px), so it spans
        // x 2..14 and the full height (y 0..8); the crop padding keeps 2 px
        // around it, giving an offset relative to the surface origin.
        Assert.Equal(12, dust.SnapshotPixelWidth);
        Assert.Equal(8, dust.SnapshotPixelHeight);
        Assert.Equal(16, dust.PixelWidth);
        Assert.Equal(12, dust.PixelHeight);
        Assert.Equal(0, dust.OffsetX);
        Assert.Equal(-2, dust.OffsetY);

        var target = new byte[dust.PixelWidth * dust.PixelHeight * 4];
        dust.Render(0, target, dust.PixelWidth, dust.PixelHeight);
        Assert.Contains(target.Where((_, index) => index % 4 == 3), alpha => alpha > 0);
    }

    private static byte[] Compose(
        byte[] mask,
        byte[] overlay,
        int width,
        int height,
        GlyphMaterial material,
        double strength) =>
        GlassDustSnapshot.Compose(
            mask,
            width * 4,
            overlay,
            width * 4,
            width,
            height,
            GlyphMaterialPolicy.BuildRecipe(material, strength),
            ColorR,
            ColorG,
            ColorB);

    private static byte[] Compose(
        byte[] mask,
        byte[] overlay,
        int width,
        int height,
        GlyphMaterialRecipe recipe) =>
        GlassDustSnapshot.Compose(
            mask,
            width * 4,
            overlay,
            width * 4,
            width,
            height,
            recipe,
            ColorR,
            ColorG,
            ColorB);

    private static (byte[] Mask, byte[] Overlay) Transparent(int width, int height) =>
        (new byte[width * height * 4], new byte[width * height * 4]);

    private static void FillMask(byte[] mask, int stride, int x, int y, int width, int height, byte alpha)
    {
        for (var row = y; row < y + height; row++)
        {
            for (var column = x; column < x + width; column++)
            {
                SetPixel(mask, stride, column, row, alpha, alpha, alpha, alpha);
            }
        }
    }

    private static void SetPixel(byte[] pixels, int stride, int x, int y, byte b, byte g, byte r, byte a)
    {
        var offset = (y * stride + x) * 4;
        pixels[offset] = b;
        pixels[offset + 1] = g;
        pixels[offset + 2] = r;
        pixels[offset + 3] = a;
    }
}
