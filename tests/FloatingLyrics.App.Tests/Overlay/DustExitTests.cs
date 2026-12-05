using FloatingLyrics.App.Overlay.Rendering;

namespace FloatingLyrics.App.Tests.Overlay;

/// <summary>
/// Locks down the ported dust exit: block splitting, margin, opaque-frame
/// sampling, complete transparency after the dissolve and source bounds.
/// </summary>
public class DustExitTests
{
    [Fact]
    public void Create_OpaqueSnapshot_ProducesParticlesAndMarginSizedBuffer()
    {
        var frame = CreateOpaqueRed(4, 4);

        using var dust = DustExit.Create(frame, 4, 4, dpr: 1, paddingPixels: 2, seed: 1234);

        Assert.True(dust.ParticleCount > 0);
        Assert.Equal(8, dust.PixelWidth);
        Assert.Equal(8, dust.PixelHeight);

        var target = new byte[dust.PixelWidth * dust.PixelHeight * 4];
        dust.Render(0, target, dust.PixelWidth, dust.PixelHeight);

        // The 4x4 snapshot sits at the margin offset, so its content occupies
        // pixels 2..5 and everything outside stays transparent.
        Assert.Equal(255, target[(2 * 8 + 2) * 4 + 3]);
        Assert.Equal(255, target[(5 * 8 + 5) * 4 + 3]);
        Assert.Equal(0, target[(1 * 8 + 1) * 4 + 3]);
        Assert.Equal(0, target[(6 * 8 + 6) * 4 + 3]);
    }

    [Fact]
    public void Render_AtZero_StillContainsTheOriginalRed()
    {
        var dust = DustExit.Create(CreateOpaqueRed(4, 4), 4, 4, dpr: 1, paddingPixels: 2, seed: 7);
        var target = new byte[dust.PixelWidth * dust.PixelHeight * 4];

        dust.Render(0, target, dust.PixelWidth, dust.PixelHeight);

        Assert.True(ContainsRed(target), "The first dust frame must still show the line's red pixels.");
    }

    [Fact]
    public void Render_AfterMaxSeconds_IsFullyTransparent()
    {
        var dust = DustExit.Create(CreateOpaqueRed(4, 4), 4, 4, dpr: 1, paddingPixels: 2, seed: 7);
        var target = new byte[dust.PixelWidth * dust.PixelHeight * 4];

        dust.Render(3.0, target, dust.PixelWidth, dust.PixelHeight);

        Assert.All(target, value => Assert.Equal(0, value));
        Assert.True(dust.Completed(3.0));
    }

    [Fact]
    public void Create_TransparentSnapshot_HasNoParticlesAndRendersTransparent()
    {
        var frame = new byte[4 * 4 * 4];
        using var dust = DustExit.Create(frame, 4, 4, dpr: 1, paddingPixels: 2, seed: 99);
        var target = new byte[dust.PixelWidth * dust.PixelHeight * 4];

        dust.Render(0.5, target, dust.PixelWidth, dust.PixelHeight);

        Assert.Equal(0, dust.ParticleCount);
        Assert.All(target, value => Assert.Equal(0, value));
    }

    [Fact]
    public void Create_InkInsidePadding_CropsToInkBoundsWithOffset()
    {
        // 16x8 snapshot with a 4x4 opaque block at (6, 2): the crop must drop
        // the empty window padding and expose its origin relative to the snapshot.
        var frame = new byte[16 * 8 * 4];
        FillOpaqueRed(frame, 16, 6, 2, 4, 4);

        using var dust = DustExit.Create(frame, 16, 8, dpr: 1, paddingPixels: 2, seed: 3);

        Assert.Equal(4, dust.OffsetX);
        Assert.Equal(0, dust.OffsetY);
        Assert.Equal(8, dust.PixelWidth);
        Assert.Equal(8, dust.PixelHeight);

        var target = new byte[dust.PixelWidth * dust.PixelHeight * 4];
        dust.Render(0, target, dust.PixelWidth, dust.PixelHeight);

        var left = 6 - dust.OffsetX;
        var top = 2 - dust.OffsetY;
        Assert.Equal(255, target[(top * dust.PixelWidth + left) * 4 + 3]);
        Assert.Equal(255, target[((top + 3) * dust.PixelWidth + left + 3) * 4 + 3]);
        Assert.Equal(0, target[0 * 4 + 3]);
    }

    [Fact]
    public void Create_CopiesOnlyInkBoundsIntoSnapshot()
    {
        var frame = new byte[16 * 8 * 4];
        FillOpaqueRed(frame, 16, 6, 2, 4, 4);
        using var dust = DustExit.Create(frame, 16, 8, dpr: 1, paddingPixels: 2, seed: 3);

        Assert.Equal(4, dust.SnapshotPixelWidth);
        Assert.Equal(4, dust.SnapshotPixelHeight);
        Assert.Equal(4, dust.OffsetX);
        Assert.Equal(0, dust.OffsetY);
    }

    [Fact]
    public void Render_MatchesExistingPlacementForOffsetInk()
    {
        var frame = new byte[16 * 8 * 4];
        FillOpaqueRed(frame, 16, 6, 2, 4, 4);
        using var dust = DustExit.Create(frame, 16, 8, dpr: 1, paddingPixels: 2, seed: 3);
        var target = new byte[dust.PixelWidth * dust.PixelHeight * 4];

        dust.Render(0, target, dust.PixelWidth, dust.PixelHeight);

        // 4x4 red block at frame (6,2); crop padding 2 -> buffer 8x8, content at (2,2).
        Assert.Equal(255, target[(2 * 8 + 2) * 4 + 3]);
        Assert.Equal(255, target[(5 * 8 + 5) * 4 + 3]);
        Assert.Equal(0, target[(0 * 8 + 0) * 4 + 3]);
    }

    [Fact]
    public void SourceRects_AlwaysLieInsideTheSnapshot()
    {
        var dust = DustExit.Create(CreateOpaqueRed(4, 4), 4, 4, dpr: 1, paddingPixels: 2, seed: 4242);
        var random = new Random(11);

        for (var i = 0; i < 100; i++)
        {
            var rect = dust.SourceRects[random.Next(dust.SourceRects.Count)];
            Assert.InRange(rect.X, 0, 4 - 1);
            Assert.InRange(rect.Y, 0, 4 - 1);
            Assert.InRange(rect.Width, 1, 4 - rect.X);
            Assert.InRange(rect.Height, 1, 4 - rect.Y);
        }
    }

    [Fact]
    public void PerCharacterGlyphShift_MovesOnlyTheAssignedParticles()
    {
        var dust = DustExit.Create(
            CreateOpaqueRed(8, 4),
            8,
            4,
            dpr: 1,
            paddingPixels: 2,
            seed: 17,
            glyphWidths: [1.0, 1.0]);

        Assert.Contains(
            Enumerable.Range(0, dust.ParticleCount),
            index => dust.GetParticleGlyphIndex(index) > 0);

        var baseline = new byte[dust.PixelWidth * dust.PixelHeight * 4];
        var shifted = new byte[baseline.Length];
        dust.Render(0, baseline, dust.PixelWidth, dust.PixelHeight);
        dust.Render(
            0,
            shifted,
            dust.PixelWidth,
            dust.PixelHeight,
            glyphShiftX: [0, 0],
            glyphShiftY: [0, 2]);

        // The right-most source block (source x=6) belongs to glyph 1 and moves
        // two pixels down: its old location clears, the shifted area appears.
        Assert.True(baseline[(3 * 12 + 8) * 4 + 3] > 0);
        Assert.Equal(0, shifted[(3 * 12 + 8) * 4 + 3]);
        Assert.True(shifted[(5 * 12 + 8) * 4 + 3] > 0);

        // Glyph 0 particles keep their pixels untouched.
        for (var y = 2; y < 4; y++)
        {
            for (var x = 2; x < 4; x++)
            {
                var offset = (y * 12 + x) * 4;
                Assert.Equal(baseline[offset + 3], shifted[offset + 3]);
            }
        }
    }

    [Fact]
    public void Completed_TransitionsAtTheDissolveLifetime()
    {
        var dust = DustExit.Create(CreateOpaqueRed(4, 4), 4, 4, dpr: 1, paddingPixels: 2, seed: 5);

        Assert.False(dust.Completed(0));
        Assert.True(dust.Completed(DustExit.MaxSeconds));
    }

    private static bool ContainsRed(byte[] pixels)
    {
        for (var i = 2; i < pixels.Length; i += 4)
        {
            if (pixels[i] > 0)
            {
                return true;
            }
        }

        return false;
    }

    private static byte[] CreateOpaqueRed(int width, int height)
    {
        var pixels = new byte[width * height * 4];
        FillOpaqueRed(pixels, width, 0, 0, width, height);
        return pixels;
    }

    private static void FillOpaqueRed(byte[] pixels, int stride, int x, int y, int width, int height)
    {
        for (var row = y; row < y + height; row++)
        {
            for (var column = x; column < x + width; column++)
            {
                var offset = (row * stride + column) * 4;
                // Pbgra32 opaque red: B, G, R, A.
                pixels[offset] = 0;
                pixels[offset + 1] = 0;
                pixels[offset + 2] = 255;
                pixels[offset + 3] = 255;
            }
        }
    }
}
