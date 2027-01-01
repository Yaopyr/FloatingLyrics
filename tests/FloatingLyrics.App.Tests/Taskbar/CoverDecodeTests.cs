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
