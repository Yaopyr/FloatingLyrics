using System.IO;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using FloatingLyrics.App.Infrastructure;

namespace FloatingLyrics.App.Taskbar;

/// <summary>
/// Decodes SMTC cover bytes at the widget's display size. The widget shows the
/// cover in a 22 DIP box, so capping the long side keeps it sharp up to 400%
/// DPI while avoiding a full-resolution bitmap in memory.
/// </summary>
internal static class CoverDecode
{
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
            if (frame.PixelWidth > MaxDecodePixels || frame.PixelHeight > MaxDecodePixels)
            {
                if (frame.PixelWidth >= frame.PixelHeight)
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
