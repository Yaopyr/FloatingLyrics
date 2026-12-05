using System.IO;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using FloatingLyrics.App.Taskbar;

namespace FloatingLyrics.App.Tests.Taskbar;

/// <summary>
/// The widget displays covers in a 22 DIP box; decoding must cap the long
/// side at <see cref="CoverDecode.MaxDecodePixels"/> without upscaling.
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
    public void Decode_LargePortrait_CapsLongSide()
    {
        var image = (BitmapSource)CoverDecode.Decode(Png(100, 300))!;
        Assert.Equal(96, image.PixelHeight);
        Assert.Equal(32, image.PixelWidth);
    }

    [Fact]
    public void Decode_InvalidBytes_ReturnsNull() =>
        Assert.Null(CoverDecode.Decode([1, 2, 3]));

    private static byte[] Png(int width, int height)
    {
        var bitmap = new WriteableBitmap(width, height, 96, 96, PixelFormats.Bgra32, null);
        var pixels = new byte[width * height * 4];
        bitmap.WritePixels(new Int32Rect(0, 0, width, height), pixels, width * 4, 0);

        var encoder = new PngBitmapEncoder();
        encoder.Frames.Add(BitmapFrame.Create(bitmap));
        using var stream = new MemoryStream();
        encoder.Save(stream);
        return stream.ToArray();
    }
}
