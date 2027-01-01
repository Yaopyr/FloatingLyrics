using System.IO;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using FloatingLyrics.App.Taskbar;

namespace FloatingLyrics.App.Tests.Taskbar;

/// <summary>
/// The widget crops covers to a 22 DIP square with UniformToFill, so the short
/// side is what stays visible; decoding must cap it at
/// <see cref="CoverDecode.MaxDecodePixels"/> without upscaling.
/// </summary>
public class CoverDecodeTests
{
    [StaFact]
    public void Decode_LargeSquare_IsCappedAt96()
    {
        var bytes = Png(200, 200);
        var image = (BitmapSource)CoverDecode.Decode(bytes)!;
        Assert.Equal(96, image.PixelWidth);
        Assert.Equal(96, image.PixelHeight);
    }

    [StaFact]
    public void Decode_SmallSquare_KeepsSourceSize()
    {
        var image = (BitmapSource)CoverDecode.Decode(Png(32, 32))!;
        Assert.Equal(32, image.PixelWidth);
        Assert.Equal(32, image.PixelHeight);
    }

    [StaFact]
    public void Decode_LargePortrait_CapsShortSide()
    {
        var image = (BitmapSource)CoverDecode.Decode(Png(100, 300))!;
        Assert.Equal(96, image.PixelWidth);
        Assert.Equal(288, image.PixelHeight);
    }

    [StaFact]
    public void Decode_LargeLandscape_CapsShortSide()
    {
        var image = (BitmapSource)CoverDecode.Decode(Png(300, 100))!;
        Assert.Equal(288, image.PixelWidth);
        Assert.Equal(96, image.PixelHeight);
    }

    [StaFact]
    public void Decode_SmallNonSquare_KeepsSourceSize()
    {
        var image = (BitmapSource)CoverDecode.Decode(Png(20, 60))!;
        Assert.Equal(20, image.PixelWidth);
        Assert.Equal(60, image.PixelHeight);
    }

    [Fact]
    public void Decode_InvalidBytes_ReturnsNull() =>
        Assert.Null(CoverDecode.Decode([1, 2, 3]));

    [StaFact]
    public void DecodePixels_ReturnsStraightBgraPixelsInRowMajorOrder()
    {
        var bytes = Png(2, 1, (232, 93, 58, 255), (31, 184, 166, 255));

        var pixels = CoverDecode.DecodePixels(bytes);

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
        var pixels = CoverDecode.DecodePixels(Png(200, 100));

        Assert.NotNull(pixels);
        Assert.Equal(192, pixels!.Value.Width);
        Assert.Equal(96, pixels.Value.Height);
        Assert.Equal(192 * 96 * 4, pixels.Value.Bgra.Length);
    }

    [StaFact]
    public void DecodePixels_SmallImage_KeepsSourceSize()
    {
        var pixels = CoverDecode.DecodePixels(Png(20, 10));

        Assert.NotNull(pixels);
        Assert.Equal(20, pixels!.Value.Width);
        Assert.Equal(10, pixels.Value.Height);
    }

    [StaFact]
    public void DecodePixels_InvalidOrEmptyBytes_ReturnsNull()
    {
        Assert.Null(CoverDecode.DecodePixels([1, 2, 3]));
        Assert.Null(CoverDecode.DecodePixels([]));
    }

    private static byte[] Png(int width, int height) => Png(width, height, []);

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
