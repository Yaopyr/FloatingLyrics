using System.Globalization;
using Color = System.Windows.Media.Color;

namespace FloatingLyrics.App.Settings.Controls;

/// <summary>
/// Converts between a #RRGGBB string and a colour. Shared by the settings
/// controls so parsing and formatting stay in one place.
/// </summary>
public static class ColorHex
{
    /// <summary>
    /// Parses an optional leading <c>#</c> plus exactly six hex digits
    /// (case-insensitive). Whitespace around the value is ignored.
    /// </summary>
    public static bool TryParse(string? text, out Color color)
    {
        color = default;
        if (string.IsNullOrWhiteSpace(text))
        {
            return false;
        }

        var value = text.Trim();
        if (value.StartsWith('#'))
        {
            value = value[1..];
        }

        if (value.Length != 6
            || !int.TryParse(value, NumberStyles.HexNumber, CultureInfo.InvariantCulture, out var rgb))
        {
            return false;
        }

        color = Color.FromRgb((byte)(rgb >> 16), (byte)(rgb >> 8), (byte)rgb);
        return true;
    }

    /// <summary>Formats the colour as <c>#RRGGBB</c>.</summary>
    public static string ToHex(Color color) => $"#{color.R:X2}{color.G:X2}{color.B:X2}";
}
