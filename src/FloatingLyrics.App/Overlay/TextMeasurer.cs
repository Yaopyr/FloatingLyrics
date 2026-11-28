using System.Globalization;
using System.Windows;
using System.Windows.Media;
using Brushes = System.Windows.Media.Brushes;
using FlowDirection = System.Windows.FlowDirection;

namespace FloatingLyrics.App.Overlay;

public readonly record struct TextMetrics(double Width, double Height, double Baseline);

public sealed class TextMeasurer
{
    public TextMetrics Measure(string text, GlyphStyle style)
    {
        ArgumentNullException.ThrowIfNull(style);

        var formatted = Build(text ?? string.Empty, style);
        return new TextMetrics(
            formatted.WidthIncludingTrailingWhitespace,
            formatted.Height,
            formatted.Baseline);
    }

    internal static FormattedText Build(string text, GlyphStyle style) => new(
        text,
        CultureInfo.CurrentUICulture,
        FlowDirection.LeftToRight,
        style.CreateTypeface(),
        style.FontSize,
        Brushes.White,
        Math.Max(0.1, style.DpiScale));
}
