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

        using var dust = DustExit.Create(frame, 4, 4, dpr: 1, marginPixels: 2, seed: 1234);

        Assert.True(dust.ParticleCount > 0);
        Assert.Equal(8, dust.PixelWidth);
        Assert.Equal(8, dust.PixelHeight);

        var target = new byte[dust.PixelWidth * dust.PixelHeight * 4];
        dust.Render(0, target, dust.PixelWidth, dust.PixelHeight);
        Assert.Equal(8 * 8, dust.PixelWidth * dust.PixelHeight);
    }

    [Fact]
    public void Render_AtZero_StillContainsTheOriginalRed()
    {
        var dust = DustExit.Create(CreateOpaqueRed(4, 4), 4, 4, dpr: 1, marginPixels: 2, seed: 7);
        var target = new byte[dust.PixelWidth * dust.PixelHeight * 4];

        dust.Render(0, target, dust.PixelWidth, dust.PixelHeight);

        Assert.True(ContainsRed(target), "The first dust frame must still show the line's red pixels.");
    }

    [Fact]
    public void Render_AfterMaxSeconds_IsFullyTransparent()
    {
        var dust = DustExit.Create(CreateOpaqueRed(4, 4), 4, 4, dpr: 1, marginPixels: 2, seed: 7);
        var target = new byte[dust.PixelWidth * dust.PixelHeight * 4];

        dust.Render(3.0, target, dust.PixelWidth, dust.PixelHeight);

        Assert.All(target, value => Assert.Equal(0, value));
        Assert.True(dust.Completed(3.0));
    }

    [Fact]
    public void Create_TransparentSnapshot_HasNoParticlesAndRendersTransparent()
    {
        var frame = new byte[4 * 4 * 4];
        using var dust = DustExit.Create(frame, 4, 4, dpr: 1, marginPixels: 2, seed: 99);
        var target = new byte[dust.PixelWidth * dust.PixelHeight * 4];

        dust.Render(0.5, target, dust.PixelWidth, dust.PixelHeight);

        Assert.Equal(0, dust.ParticleCount);
        Assert.All(target, value => Assert.Equal(0, value));
    }

    [Fact]
    public void SourceRects_AlwaysLieInsideTheSnapshot()
    {
        var dust = DustExit.Create(CreateOpaqueRed(4, 4), 4, 4, dpr: 1, marginPixels: 2, seed: 4242);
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
    public void Completed_TransitionsAtTheDissolveLifetime()
    {
        var dust = DustExit.Create(CreateOpaqueRed(4, 4), 4, 4, dpr: 1, marginPixels: 2, seed: 5);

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
        for (var i = 0; i < pixels.Length; i += 4)
        {
            // Pbgra32 opaque red: B, G, R, A.
            pixels[i] = 0;
            pixels[i + 1] = 0;
            pixels[i + 2] = 255;
            pixels[i + 3] = 255;
        }

        return pixels;
    }
}
