using System.IO;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using FloatingLyrics.App.Infrastructure;

namespace FloatingLyrics.App.Cover;

/// <summary>
/// Decoded cover pixels in straight-alpha BGRA32, row-major, at the capped
/// decode size. Shared by the widget bitmap and the 封面调色板 extractor.
/// </summary>
internal readonly record struct CoverPixels(byte[] Bgra, int Width, int Height);

/// <summary>
/// Decodes SMTC cover bytes once at a capped short side. The taskbar widget
/// crops the cover to a 22 DIP square with UniformToFill, so the short side is
/// what stays visible; capping it keeps the crop sharp up to 400% DPI for any
/// aspect ratio while avoiding a full-resolution bitmap in memory. Both the
/// widget bitmap and the 封面调色板 extraction decode through here, so the two
/// consumers share one size policy and the palette pipeline does not depend on
/// the widget's namespace.
/// </summary>
internal static class CoverPixelDecoder
{
    /// <summary>
    /// Cap for the short side; the square crop shown by the widget stays sharp
    /// up to 400% DPI for any aspect ratio.
    /// </summary>
    internal const int MaxDecodePixels = 96;

    /// <summary>
    /// Decodes <paramref name="bytes"/> at the shared cap into a frozen bitmap;
    /// invalid, empty or undecodable data returns <c>null</c> without throwing.
    /// </summary>
    internal static BitmapSource? DecodeBitmap(byte[] bytes)
    {
        if (bytes is null || bytes.Length == 0)
        {
            return null;
        }

        try
        {
            using var probe = new MemoryStream(bytes, writable: false);
            var frame = BitmapDecoder.Create(
                probe,
                BitmapCreateOptions.DelayCreation,
                BitmapCacheOption.None).Frames[0];

            // A separate stream over the same buffer: the delayed decoder
            // keeps ownership of its stream while BitmapImage reads.
            using var stream = new MemoryStream(bytes, writable: false);
            var bitmap = new BitmapImage();
            bitmap.BeginInit();
            bitmap.CacheOption = BitmapCacheOption.OnLoad;
            bitmap.StreamSource = stream;
            // UniformToFill crops to a square, so the short side is what the
            // user sees; cap it and let WPF scale the long side proportionally.
            if (Math.Min(frame.PixelWidth, frame.PixelHeight) > MaxDecodePixels)
            {
                if (frame.PixelWidth <= frame.PixelHeight)
                {
                    bitmap.DecodePixelWidth = MaxDecodePixels;
                }
                else
                {
                    bitmap.DecodePixelHeight = MaxDecodePixels;
                }
            }

            bitmap.EndInit();
            bitmap.Freeze();
            return bitmap;
        }
        catch (Exception ex)
        {
            AppLog.Warn($"Cover decode failed: {ex.GetType().Name}: {ex.Message}");
            return null;
        }
    }

    /// <summary>
    /// Decodes <paramref name="bytes"/> at the shared cap and returns straight
    /// BGRA32 pixels for the 封面调色板 extractor. Invalid, empty or
    /// undecodable data returns <c>null</c> without throwing.
    /// </summary>
    internal static CoverPixels? DecodePixels(byte[] bytes)
    {
        if (bytes is null || bytes.Length == 0)
        {
            return null;
        }

        try
        {
            var source = DecodeBitmap(bytes);
            if (source is null)
            {
                return null;
            }

            var bgra = source.Format == PixelFormats.Bgra32
                ? source
                : new FormatConvertedBitmap(source, PixelFormats.Bgra32, null, 0.0);
            var stride = bgra.PixelWidth * 4;
            var pixels = new byte[stride * bgra.PixelHeight];
            bgra.CopyPixels(pixels, stride, 0);
            return new CoverPixels(pixels, bgra.PixelWidth, bgra.PixelHeight);
        }
        catch (Exception ex)
        {
            AppLog.Warn($"Cover pixel decode failed: {ex.GetType().Name}: {ex.Message}");
            return null;
        }
    }
}
