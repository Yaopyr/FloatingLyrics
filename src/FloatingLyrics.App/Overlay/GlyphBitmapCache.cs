using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Color = System.Windows.Media.Color;
using Pen = System.Windows.Media.Pen;
using Point = System.Windows.Point;

namespace FloatingLyrics.App.Overlay;

/// <summary>
/// Bakes each glyph string (outline + glow + fill) into a frozen bitmap so the
/// render path never uses per-glyph <c>DropShadowEffect</c> or live geometry.
/// </summary>
public sealed class GlyphBitmapCache
{
    private const int Capacity = 500;
    private const int GlowDirections = 16;
    private static readonly double[] GlowFalloff = [1.0, 0.55];

    private readonly TextMeasurer _measurer = new();
    private readonly Dictionary<Key, LinkedListNode<Entry>> _map = new();
    private readonly LinkedList<Entry> _order = new();

    public BitmapSource Get(string text, GlyphStyle style)
    {
        ArgumentNullException.ThrowIfNull(style);

        var key = new Key(text ?? string.Empty, style);
        if (_map.TryGetValue(key, out var existing))
        {
            _order.Remove(existing);
            _order.AddFirst(existing);
            return existing.Value.Bitmap;
        }

        var bitmap = Render(key.Text, style);
        var node = _order.AddFirst(new Entry(key, bitmap));
        _map[key] = node;
        Trim();
        return bitmap;
    }

    public void Clear()
    {
        _map.Clear();
        _order.Clear();
    }

    internal static double ComputePadding(GlyphStyle style)
    {
        var glowRadius = style.GlowStrength > 0 ? GlowRadius(style) * GlowFalloff[0] : 0;
        return Math.Ceiling(glowRadius + style.OutlineThickness + 1);
    }

    private static double GlowRadius(GlyphStyle style) => Math.Max(2, style.FontSize * 0.06);

    private void Trim()
    {
        while (_order.Count > Capacity && _order.Last is { } last)
        {
            _map.Remove(last.Value.Key);
            _order.RemoveLast();
        }
    }

    private BitmapSource Render(string text, GlyphStyle style)
    {
        var metrics = _measurer.Measure(text, style);
        var padding = ComputePadding(style);
        var widthDip = Math.Max(1, metrics.Width + padding * 2);
        var heightDip = Math.Max(1, metrics.Height + padding * 2);
        var dpi = Math.Max(0.1, style.DpiScale);
        var pixelWidth = Math.Max(1, (int)Math.Ceiling(widthDip * dpi));
        var pixelHeight = Math.Max(1, (int)Math.Ceiling(heightDip * dpi));

        var visual = new DrawingVisual();
        using (var context = visual.RenderOpen())
        {
            var formatted = TextMeasurer.Build(text, style);
            var geometry = formatted.BuildGeometry(new Point(padding, padding));
            if (geometry.CanFreeze)
            {
                geometry.Freeze();
            }

            DrawGlow(context, geometry, style);

            if (style.OutlineThickness > 0)
            {
                var pen = new Pen(new SolidColorBrush(style.OutlineColor), style.OutlineThickness * 2);
                pen.Freeze();
                context.DrawGeometry(null, pen, geometry);
            }

            var fill = new SolidColorBrush(style.Color);
            fill.Freeze();
            context.DrawGeometry(fill, null, geometry);
        }

        var target = new RenderTargetBitmap(
            pixelWidth,
            pixelHeight,
            96 * dpi,
            96 * dpi,
            PixelFormats.Pbgra32);
        target.Render(visual);
        target.Freeze();
        return target;
    }

    private static void DrawGlow(DrawingContext context, Geometry geometry, GlyphStyle style)
    {
        if (style.GlowStrength <= 0)
        {
            return;
        }

        var radius = GlowRadius(style);
        var alpha = (byte)Math.Clamp((int)Math.Round(255 * 0.18 * style.GlowStrength), 0, 255);
        var brush = new SolidColorBrush(Color.FromArgb(alpha, style.Color.R, style.Color.G, style.Color.B));
        brush.Freeze();

        for (var i = 0; i < GlowDirections; i++)
        {
            var angle = Math.PI * 2 * i / GlowDirections;
            foreach (var falloff in GlowFalloff)
            {
                var offsetX = Math.Cos(angle) * radius * falloff;
                var offsetY = Math.Sin(angle) * radius * falloff;
                context.PushTransform(new TranslateTransform(offsetX, offsetY));
                context.DrawGeometry(brush, null, geometry);
                context.Pop();
            }
        }
    }

    private readonly record struct Key(string Text, GlyphStyle Style);

    private sealed record Entry(Key Key, BitmapSource Bitmap);
}
