using FloatingLyrics.Core.Cover;
using Color = System.Windows.Media.Color;

namespace FloatingLyrics.App.Cover;

/// <summary>
/// Maps Core cover colours to WPF colours at the app boundary; the Core cover
/// palette itself stays free of WPF types.
/// </summary>
internal static class CoverColorExtensions
{
    public static Color ToWpfColor(this CoverColor color) => Color.FromRgb(color.Red, color.Green, color.Blue);
}
