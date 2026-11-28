using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Animation;
using FloatingLyrics.Core.Lyrics;
using Color = System.Windows.Media.Color;
using Image = System.Windows.Controls.Image;
using Size = System.Windows.Size;

namespace FloatingLyrics.App.Overlay;

/// <summary>
/// Lays out one lyric line as a row of baked glyph images (one per unit) inside a
/// transparent canvas and drives the per-unit pop animations.
/// </summary>
public sealed class LyricLineVisual : Canvas
{
    private const double TranslationGap = 6;

    private readonly List<Image> _unitImages = [];
    private readonly List<double> _restingRotations = [];
    private readonly AnimationSettings _animation;
    private readonly Random _random = new();
    private readonly TextMeasurer _measurer = new();
    private Image? _translationImage;
    private double _translationOpacity;

    public LyricLineVisual(
        LyricLine line,
        LineStyle style,
        GlyphBitmapCache cache,
        AnimationSettings animation,
        TranslationStyle? translation)
    {
        ArgumentNullException.ThrowIfNull(line);
        ArgumentNullException.ThrowIfNull(style);
        ArgumentNullException.ThrowIfNull(cache);
        ArgumentNullException.ThrowIfNull(animation);

        _animation = animation;
        ClipToBounds = false;
        IsHitTestVisible = false;
        Opacity = Math.Clamp(style.Opacity, 0, 1);

        var dpi = style.DpiScale > 0
            ? style.DpiScale
            : VisualTreeHelper.GetDpi(this).PixelsPerDip;
        var padding = GlyphBitmapCache.ComputePadding(
            CreateGlyphStyle(style, style.BaseColor, style.FontSize, style.Weight, dpi));

        var cursor = padding;
        var contentWidth = padding * 2;
        var contentHeight = padding * 2;

        for (var i = 0; i < line.Units.Count; i++)
        {
            var unit = line.Units[i];
            var glyphStyle = CreateGlyphStyle(style, GetUnitColor(style, i), style.FontSize, style.Weight, dpi);
            var metrics = _measurer.Measure(unit.Text, glyphStyle);

            if (unit.SpaceBefore)
            {
                cursor += _measurer.Measure(" ", glyphStyle).Width;
            }

            var image = new Image
            {
                Source = cache.Get(unit.Text, glyphStyle),
                Width = metrics.Width + padding * 2,
                Height = metrics.Height + padding * 2,
                Stretch = Stretch.Fill,
                Opacity = 0,
                IsHitTestVisible = false,
            };

            var offsetX = NextJitter(animation.JitterPixels);
            var offsetY = NextJitter(animation.JitterPixels);
            SetLeft(image, cursor - padding + offsetX);
            SetTop(image, offsetY);
            Children.Add(image);

            _unitImages.Add(image);
            _restingRotations.Add(NextJitter(animation.JitterDegrees));

            cursor += metrics.Width;
            contentWidth = Math.Max(contentWidth, cursor + padding);
            contentHeight = Math.Max(contentHeight, metrics.Height + padding * 2);
        }

        if (translation is not null && !string.IsNullOrWhiteSpace(line.Translation))
        {
            var translationFontSize = Math.Max(8, style.FontSize * Math.Max(0.1, translation.Scale));
            var glyphStyle = CreateGlyphStyle(
                style,
                style.BaseColor,
                translationFontSize,
                FontWeights.Normal,
                dpi);
            var metrics = _measurer.Measure(line.Translation, glyphStyle);
            var translationPadding = GlyphBitmapCache.ComputePadding(glyphStyle);
            var image = new Image
            {
                Source = cache.Get(line.Translation, glyphStyle),
                Width = metrics.Width + translationPadding * 2,
                Height = metrics.Height + translationPadding * 2,
                Stretch = Stretch.Fill,
                Opacity = 0,
                IsHitTestVisible = false,
            };

            // A long translation must widen the line instead of being clipped.
            contentWidth = Math.Max(contentWidth, image.Width);
            var top = contentHeight + TranslationGap;
            SetLeft(image, Math.Max(0, (contentWidth - image.Width) / 2));
            SetTop(image, top);
            Children.Add(image);

            _translationImage = image;
            _translationOpacity = Math.Clamp(translation.Opacity, 0, 1);
            contentHeight = top + image.Height;
        }

        ContentSize = new Size(Math.Max(1, contentWidth), Math.Max(1, contentHeight));
        Width = ContentSize.Width;
        Height = ContentSize.Height;
    }

    public Size ContentSize { get; }

    public void Pop(int unitIndex, bool animate)
    {
        if (unitIndex < 0 || unitIndex >= _unitImages.Count)
        {
            return;
        }

        AnimationCatalog.Pop(
            _unitImages[unitIndex],
            _restingRotations[unitIndex],
            _animation,
            _random,
            animate);
    }

    public void ShowTranslation()
    {
        if (_translationImage is null)
        {
            return;
        }

        _translationImage.BeginAnimation(
            OpacityProperty,
            new DoubleAnimation(0, _translationOpacity, TimeSpan.FromMilliseconds(300))
            {
                EasingFunction = new QuadraticEase { EasingMode = EasingMode.EaseOut },
            });
    }

    private static GlyphStyle CreateGlyphStyle(
        LineStyle style,
        Color color,
        double fontSize,
        FontWeight weight,
        double dpi) => new(
            style.FontFamily,
            fontSize,
            weight,
            color,
            style.OutlineColor,
            style.OutlineThickness,
            style.GlowStrength,
            dpi);

    private static Color GetUnitColor(LineStyle style, int index) =>
        style.RandomColorGlow && style.Palette.Count > 0
            ? style.Palette[index % style.Palette.Count]
            : style.BaseColor;

    private double NextJitter(double amplitude) =>
        amplitude <= 0 ? 0 : (_random.NextDouble() * 2 - 1) * amplitude;
}
