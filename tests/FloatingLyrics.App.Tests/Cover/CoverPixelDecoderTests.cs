using System.IO;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using FloatingLyrics.App.Cover;

namespace FloatingLyrics.App.Tests.Cover;

/// <summary>
/// The shared cover pixel decoder: straight-alpha BGRA32, row-major, at the
/// 96 px short-side cap the widget and the 封面调色板 extractor both use.
/// </summary>
public class CoverPixelDecoderTests
{
    [StaFact]
    public void DecodePixels_ReturnsStraightBgraPixelsInRowMajorOrder()
    {
        var bytes = Png(2, 1, (232, 93, 58, 255), (31, 184, 166, 255));

        var pixels = CoverPixelDecoder.DecodePixels(bytes);

        Assert.NotNull(pixels);
        var value = pixels!.Value;
        Assert.Equal(2, value.Width);
        Assert.Equal(1, value.Height);
        Assert.Equal(8, value.Bgra.Length);

        // BGRA byte order, straight alpha.
        Assert.Equal(new byte[] { 58, 93, 232, 255, 166, 184, 31, 255 }, value.Bgra);
    }

    [StaFact]
    public void DecodePixels_LargeImage_IsCappedAt96OnTheShortSide()
    {
        var pixels = CoverPixelDecoder.DecodePixels(Png(200, 100));

        Assert.NotNull(pixels);
        Assert.Equal(192, pixels!.Value.Width);
        Assert.Equal(96, pixels.Value.Height);
        Assert.Equal(192 * 96 * 4, pixels.Value.Bgra.Length);
    }

    [StaFact]
    public void DecodePixels_SmallImage_KeepsSourceSize()
    {
        var pixels = CoverPixelDecoder.DecodePixels(Png(20, 10));

        Assert.NotNull(pixels);
        Assert.Equal(20, pixels!.Value.Width);
        Assert.Equal(10, pixels.Value.Height);
    }

    [StaFact]
    public void DecodePixels_InvalidOrEmptyBytes_ReturnsNull()
    {
        Assert.Null(CoverPixelDecoder.DecodePixels([1, 2, 3]));
        Assert.Null(CoverPixelDecoder.DecodePixels([]));
    }

    private static byte[] Png(int width, int height, params (byte R, byte G, byte B, byte A)[] colors)
    {
        var bitmap = new WriteableBitmap(width, height, 96, 96, PixelFormats.Bgra32, null);
        var pixels = new byte[width * height * 4];
        var count = Math.Min(colors.Length, width * height);
        for (var index = 0; index < count; index++)
        {
            var (red, green, blue, alpha) = colors[index];
            var offset = index * 4;
            pixels[offset] = blue;
            pixels[offset + 1] = green;
            pixels[offset + 2] = red;
            pixels[offset + 3] = alpha;
        }

        bitmap.WritePixels(new Int32Rect(0, 0, width, height), pixels, width * 4, 0);

        var encoder = new PngBitmapEncoder();
        encoder.Frames.Add(BitmapFrame.Create(bitmap));
        using var stream = new MemoryStream();
        encoder.Save(stream);
        return stream.ToArray();
    }
}
