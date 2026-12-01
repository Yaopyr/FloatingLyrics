using Color = System.Windows.Media.Color;

namespace FloatingLyrics.App.Settings.Controls;

/// <summary>
/// Hue in degrees [0, 360), saturation and value in [0, 1]. Alpha is not part
/// of the model because the configuration only stores #RRGGBB.
/// </summary>
public readonly record struct HsvColor(double Hue, double Saturation, double Value);

/// <summary>
/// Converts between the RGB colours used by WPF and <see cref="HsvColor"/>.
/// Pure functions so the picker stays testable without a visual tree.
/// </summary>
public static class ColorHsv
{
    private const double HueRange = 360.0;

    /// <summary>Converts an RGB colour to hue/saturation/value.</summary>
    public static HsvColor FromRgb(Color color)
    {
        var red = color.R / 255.0;
        var green = color.G / 255.0;
        var blue = color.B / 255.0;

        var max = Math.Max(red, Math.Max(green, blue));
        var min = Math.Min(red, Math.Min(green, blue));
        var delta = max - min;

        var value = max;
        var saturation = max <= 0 ? 0 : delta / max;

        double hue;
        if (delta <= 0)
        {
            hue = 0;
        }
        else if (max == red)
        {
            hue = 60 * (((green - blue) / delta) % 6);
        }
        else if (max == green)
        {
            hue = 60 * (((blue - red) / delta) + 2);
        }
        else
        {
            hue = 60 * (((red - green) / delta) + 4);
        }

        return new HsvColor(NormalizeHue(hue), saturation, value);
    }

    /// <summary>Converts hue/saturation/value to an RGB colour.</summary>
    public static Color ToRgb(HsvColor hsv) => ToRgb(hsv.Hue, hsv.Saturation, hsv.Value);

    /// <summary>Converts hue/saturation/value to an RGB colour.</summary>
    public static Color ToRgb(double hue, double saturation, double value)
    {
        hue = NormalizeHue(hue);
        saturation = Clamp01(saturation);
        value = Clamp01(value);

        var chroma = value * saturation;
        var sector = hue / 60.0;
        var secondary = chroma * (1 - Math.Abs((sector % 2) - 1));
        var offset = value - chroma;

        var (red, green, blue) = sector switch
        {
            < 1 => (chroma, secondary, 0.0),
            < 2 => (secondary, chroma, 0.0),
            < 3 => (0.0, chroma, secondary),
            < 4 => (0.0, secondary, chroma),
            < 5 => (secondary, 0.0, chroma),
            _ => (chroma, 0.0, secondary),
        };

        return Color.FromRgb(ToByte(red + offset), ToByte(green + offset), ToByte(blue + offset));
    }

    private static double NormalizeHue(double hue)
    {
        var normalized = hue % HueRange;
        if (normalized < 0)
        {
            normalized += HueRange;
        }

        return normalized >= HueRange ? 0 : normalized;
    }

    private static double Clamp01(double value) => value switch
    {
        < 0 => 0,
        > 1 => 1,
        _ => value,
    };

    private static byte ToByte(double value) => (byte)Math.Round(Math.Clamp(value, 0, 1) * 255.0);
}
