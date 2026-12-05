using System.IO;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using FloatingLyrics.App.Infrastructure;

namespace FloatingLyrics.App.Taskbar;

/// <summary>
/// Decodes SMTC cover bytes at the widget's display size. The widget crops the
/// cover to a 22 DIP square with UniformToFill, so the short side is what stays
/// visible; capping it keeps the crop sharp up to 400% DPI for any aspect
/// ratio while avoiding a full-resolution bitmap in memory.
/// </summary>
internal static class CoverDecode
{
    /// <summary>
    /// Cap for the short side; the square crop shown by the widget stays sharp
    /// up to 400% DPI for any aspect ratio.
    /// </summary>
    internal const int MaxDecodePixels = 96;

    internal static ImageSource? Decode(byte[] bytes)
    {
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
            AppLog.Warn($"Taskbar widget cover decode failed: {ex.GetType().Name}: {ex.Message}");
            return null;
        }
    }
}
