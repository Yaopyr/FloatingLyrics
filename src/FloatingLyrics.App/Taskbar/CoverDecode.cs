using System.Windows.Media;
using FloatingLyrics.App.Cover;

namespace FloatingLyrics.App.Taskbar;

/// <summary>
/// Decodes SMTC cover bytes for the taskbar widget at the shared short-side cap
/// (<see cref="CoverPixelDecoder"/>). The widget crops the cover to a 22 DIP
/// square with UniformToFill, so the short side is what stays visible; capping
/// it keeps the crop sharp up to 400% DPI for any aspect ratio while avoiding a
/// full-resolution bitmap in memory.
/// </summary>
internal static class CoverDecode
{
    /// <summary>
    /// Cap for the short side; the square crop shown by the widget stays sharp
    /// up to 400% DPI for any aspect ratio. Re-exported from the shared decoder
    /// so the widget and the 封面调色板 extraction cannot drift apart.
    /// </summary>
    internal const int MaxDecodePixels = CoverPixelDecoder.MaxDecodePixels;

    internal static ImageSource? Decode(byte[] bytes) => CoverPixelDecoder.DecodeBitmap(bytes);
}
