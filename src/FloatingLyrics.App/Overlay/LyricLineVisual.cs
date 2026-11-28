using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Animation;
using FloatingLyrics.Core.Lyrics;
using Color = System.Windows.Media.Color;
using Image = System.Windows.Controls.Image;
using Point = System.Windows.Point;
using Size = System.Windows.Size;

namespace FloatingLyrics.App.Overlay;

/// <summary>
/// Lays out one lyric line as a row of baked glyph images (one per unit) inside a
/// transparent canvas and drives the per-unit pop animations plus the 2.5D pose,
/// floating drift and per-glyph shake layers.
/// </summary>
public sealed class LyricLineVisual : Canvas
{
    private const double TranslationGap = 6;
    private const double FloatRotationAmplitude = 0.6;
    private const double MinFloatPeriodSeconds = 6;
    private const double MaxFloatPeriodSeconds = 12;
    private const double MinShakePeriodMs = 90;
    private const double MaxShakePeriodMs = 180;

    private readonly List<Image> _unitImages = [];
    private readonly List<double> _restingRotations = [];
    private readonly AnimationSettings _animation;
    private readonly Random _random = new();
    private readonly TextMeasurer _measurer = new();
    private readonly Canvas _motionLayer;
    private readonly List<TranslateTransform> _shakeTransforms = [];
    private Image? _translationImage;
    private double _translationOpacity;
    private Storyboard? _floatStoryboard;
    private Storyboard? _shakeStoryboard;
    private bool _motionControllable;
    private bool _motionStarted;
    private bool _motionEnabled;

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

        // 2.5D is decorative motion, so the system-wide animation setting gates
        // both the line pose and every storyboard we would otherwise start.
        var motionAllowed = SystemParameters.ClientAreaAnimation;

        var dpi = style.DpiScale > 0
            ? style.DpiScale
            : VisualTreeHelper.GetDpi(this).PixelsPerDip;
        var padding = GlyphBitmapCache.ComputePadding(
            CreateGlyphStyle(style, style.BaseColor, style.FontSize, style.Weight, dpi));

        // Resolve the sentence direction once so the depth gradient and the
        // pose tilt always share the same far/near side.
        var direction = DepthLayout.ResolveDirection(_animation.Direction, NextRandomUnit());

        var pose = DepthLayout.LinePose(
            _animation.DepthStrength,
            direction,
            NextRandomUnit(),
            NextRandomUnit());
        var poseEnabled = motionAllowed && _animation.DepthStrength > 0;
        var widthInflation = poseEnabled ? pose.WidthInflation : 1.0;
        var heightInflation = poseEnabled ? pose.HeightInflation : 1.0;

        var floatRotate = new RotateTransform();
        var floatTranslate = new TranslateTransform();
        _motionLayer = new Canvas
        {
            ClipToBounds = false,
            IsHitTestVisible = false,
            RenderTransformOrigin = new Point(0.5, 0.5),
            RenderTransform = new TransformGroup
            {
                Children = { floatRotate, floatTranslate },
            },
        };

        // First pass: measure every unit and derive its advance from the
        // leading space plus the glyph box only. The baked bitmap's transparent
        // glow/outline padding stays out of the advance so that padding can
        // overlap instead of widening every line. Normalized centers then feed
        // the depth gradient so the far side tightens and the near side widens.
        var unitCount = line.Units.Count;
        var glyphStyles = new GlyphStyle[unitCount];
        var metricsList = new TextMetrics[unitCount];
        var spaceWidths = new double[unitCount];
        var advanceWidths = new double[unitCount];
        var baseHeights = new double[unitCount];
        var totalAdvance = 0.0;

        for (var i = 0; i < unitCount; i++)
        {
            var unit = line.Units[i];
            var glyphStyle = CreateGlyphStyle(style, GetUnitColor(style, i), style.FontSize, style.Weight, dpi);
            var metrics = _measurer.Measure(unit.Text, glyphStyle);
            var spaceWidth = unit.SpaceBefore ? _measurer.Measure(" ", glyphStyle).Width : 0;

            glyphStyles[i] = glyphStyle;
            metricsList[i] = metrics;
            spaceWidths[i] = spaceWidth;
            advanceWidths[i] = spaceWidth + metrics.Width;
            baseHeights[i] = metrics.Height + padding * 2;
            totalAdvance += advanceWidths[i];
        }

        // Second pass: place the hosts cumulatively on the scaled advances so
        // the whole sentence leans toward the near side instead of jittering
        // each glyph independently. Each host shifts left by its scaled padding
        // so adjacent transparent glow/outline padding overlaps rather than
        // adding real inter-glyph spacing.
        var scaledAdvances = DepthLayout.ScaledWidths(advanceWidths, _animation.DepthStrength, direction);
        var cursor = 0.0;
        var advanceCursor = 0.0;
        var contentWidth = 0.0;
        var contentHeight = padding * 2;
        var slots = new List<(Canvas Host, double Left, double Top)>(unitCount);

        for (var i = 0; i < unitCount; i++)
        {
            var position = totalAdvance <= 0
                ? 0.5
                : (advanceCursor + advanceWidths[i] / 2) / totalAdvance;
            var depth = DepthLayout.UnitDepth(_animation.DepthStrength, position, direction);

            var scaledAdvance = scaledAdvances[i];
            var scaledHeight = baseHeights[i] * depth.Scale;
            var scaledPadding = padding * depth.Scale;
            var imageWidth = Math.Max(0, (metricsList[i].Width + padding * 2) * depth.Scale);

            var image = new Image
            {
                Source = cache.Get(line.Units[i].Text, glyphStyles[i]),
                Width = imageWidth,
                Height = scaledHeight,
                Stretch = Stretch.Fill,
                Opacity = 0,
                IsHitTestVisible = false,
            };

            var shake = new TranslateTransform();
            var host = new Canvas
            {
                Width = imageWidth,
                Height = baseHeights[i],
                Opacity = Math.Clamp(depth.Opacity, 0, 1),
                IsHitTestVisible = false,
                RenderTransform = shake,
            };

            // The leading space offsets the image inside the host; the glyph
            // box keeps its transparent padding. Depth owns the image
            // Width/Height while Pop only animates its RenderTransform and
            // Opacity.
            Canvas.SetLeft(image, spaceWidths[i] * depth.Scale);
            Canvas.SetTop(
                image,
                (baseHeights[i] - scaledHeight) / 2 + depth.VerticalOffset);
            host.Children.Add(image);

            // Static jitter is applied after scaling so neighbours keep their
            // gradient order.
            slots.Add((
                host,
                cursor - scaledPadding + NextJitter(animation.JitterPixels),
                NextJitter(animation.JitterPixels)));
            _motionLayer.Children.Add(host);
            _shakeTransforms.Add(shake);

            _unitImages.Add(image);
            _restingRotations.Add(NextJitter(animation.JitterDegrees));

            cursor += scaledAdvance;
            advanceCursor += advanceWidths[i];
            contentWidth = Math.Max(contentWidth, cursor + scaledPadding);
            contentHeight = Math.Max(
                contentHeight,
                (baseHeights[i] + scaledHeight) / 2 + Math.Abs(depth.VerticalOffset));
        }

        var translationTop = 0.0;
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
            translationTop = contentHeight + TranslationGap;
            _motionLayer.Children.Add(image);

            _translationImage = image;
            _translationOpacity = Math.Clamp(translation.Opacity, 0, 1);
            contentHeight = translationTop + image.Height;
        }

        // Inflate the measured content so the line pose and the float/shake
        // drift cannot clip the glyphs, and center the row inside the result.
        var floatMargin = Math.Clamp(_animation.FloatAmplitude, 0, 16);
        var shakeMargin = Math.Clamp(_animation.ShakeAmplitude, 0, 8);
        var motionMarginX = motionAllowed
            ? floatMargin * 0.6 + shakeMargin + 4 + contentWidth * 0.012
            : 0;
        var motionMarginY = motionAllowed
            ? floatMargin + shakeMargin + 4 + contentHeight * 0.012
            : 0;
        var inflatedWidth = Math.Max(1, contentWidth * widthInflation + motionMarginX * 2);
        var inflatedHeight = Math.Max(1, contentHeight * heightInflation + motionMarginY * 2);
        var offsetX = (inflatedWidth - contentWidth) / 2;
        var offsetY = (inflatedHeight - contentHeight) / 2;

        foreach (var (host, left, top) in slots)
        {
            Canvas.SetLeft(host, left + offsetX);
            Canvas.SetTop(host, top + offsetY);
        }

        if (_translationImage is not null)
        {
            Canvas.SetLeft(_translationImage, Math.Max(0, (contentWidth - _translationImage.Width) / 2) + offsetX);
            Canvas.SetTop(_translationImage, translationTop + offsetY);
        }

        _motionLayer.Width = inflatedWidth;
        _motionLayer.Height = inflatedHeight;
        Children.Add(_motionLayer);

        ContentSize = new Size(inflatedWidth, inflatedHeight);
        Width = ContentSize.Width;
        Height = ContentSize.Height;

        if (poseEnabled)
        {
            ApplyPose(pose, ContentSize);
        }

        if (motionAllowed)
        {
            BuildMotion(floatTranslate, floatRotate);
        }
    }

    public Size ContentSize { get; }

    /// <summary>
    /// Starts, pauses, or resumes the float and shake storyboards. Pausing keeps
    /// the clock state so resuming never snaps the glyphs back to rest; a line
    /// that has never started simply stays at rest until motion is enabled.
    /// </summary>
    public void SetMotionEnabled(bool enabled)
    {
        if (!_motionControllable)
        {
            return;
        }

        enabled = enabled && SystemParameters.ClientAreaAnimation;
        if (_motionStarted && enabled == _motionEnabled)
        {
            return;
        }

        if (!enabled)
        {
            if (!_motionStarted)
            {
                _motionEnabled = false;
                return;
            }

            _motionEnabled = false;
            _floatStoryboard?.Pause(this);
            _shakeStoryboard?.Pause(this);
            return;
        }

        if (!_motionStarted)
        {
            _motionStarted = true;
            _floatStoryboard?.Begin(this, true);
            _shakeStoryboard?.Begin(this, true);
        }
        else
        {
            _floatStoryboard?.Resume(this);
            _shakeStoryboard?.Resume(this);
        }

        _motionEnabled = true;
    }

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

    private void BuildMotion(TranslateTransform floatTranslate, RotateTransform floatRotate)
    {
        var floatAmplitude = Math.Clamp(_animation.FloatAmplitude, 0, 16);
        var shakeAmplitude = Math.Clamp(_animation.ShakeAmplitude, 0, 8);
        var hasFloat = floatAmplitude > 0;
        var hasShake = shakeAmplitude > 0;
        if (!hasFloat && !hasShake)
        {
            return;
        }

        _motionControllable = true;

        if (hasFloat)
        {
            var speed = Math.Clamp(_animation.FloatSpeed, 0.2, 2.5);
            var period = TimeSpan.FromSeconds(
                (MinFloatPeriodSeconds + _random.NextDouble() * (MaxFloatPeriodSeconds - MinFloatPeriodSeconds))
                / speed);

            var storyboard = new Storyboard();
            AddOscillation(storyboard, floatTranslate, TranslateTransform.XProperty, floatAmplitude * 0.6, period);
            AddOscillation(storyboard, floatTranslate, TranslateTransform.YProperty, floatAmplitude, period);
            AddOscillation(storyboard, floatRotate, RotateTransform.AngleProperty, FloatRotationAmplitude, period);
            _floatStoryboard = storyboard;
        }

        if (hasShake)
        {
            var period = TimeSpan.FromMilliseconds(
                MinShakePeriodMs + _random.NextDouble() * (MaxShakePeriodMs - MinShakePeriodMs));

            var storyboard = new Storyboard();
            foreach (var transform in _shakeTransforms)
            {
                AddShake(storyboard, transform, TranslateTransform.XProperty, shakeAmplitude, period);
                AddShake(storyboard, transform, TranslateTransform.YProperty, shakeAmplitude, period);
            }

            _shakeStoryboard = storyboard;
        }
    }

    /// <summary>
    /// Adds a smooth forever oscillation between -amplitude and +amplitude. A
    /// negative begin time starts the clock at a random point of the cycle so
    /// each layer moves independently from the others.
    /// </summary>
    private void AddOscillation(
        Storyboard storyboard,
        DependencyObject target,
        DependencyProperty property,
        double amplitude,
        TimeSpan period)
    {
        var start = _random.Next(2) == 0 ? -amplitude : amplitude;
        var spline = new KeySpline(0.4, 0, 0.6, 1);
        var animation = new DoubleAnimationUsingKeyFrames
        {
            Duration = period,
            RepeatBehavior = RepeatBehavior.Forever,
            BeginTime = -TimeSpan.FromTicks((long)(_random.NextDouble() * period.Ticks)),
        };

        animation.KeyFrames.Add(new SplineDoubleKeyFrame(start, KeyTime.FromPercent(0), spline));
        animation.KeyFrames.Add(new SplineDoubleKeyFrame(-start, KeyTime.FromPercent(0.5), spline));
        animation.KeyFrames.Add(new SplineDoubleKeyFrame(start, KeyTime.FromPercent(1), spline));

        Storyboard.SetTarget(animation, target);
        Storyboard.SetTargetProperty(animation, new PropertyPath(property));
        storyboard.Children.Add(animation);
    }

    /// <summary>
    /// Adds a fast pseudo-random jitter: a few random keyframes per period plus
    /// a random start phase make the shake feel organic without ever exceeding
    /// the configured amplitude.
    /// </summary>
    private void AddShake(
        Storyboard storyboard,
        DependencyObject target,
        DependencyProperty property,
        double amplitude,
        TimeSpan period)
    {
        var frameCount = _random.Next(3, 6);
        var spline = new KeySpline(0.35, 0, 0.65, 1);
        var animation = new DoubleAnimationUsingKeyFrames
        {
            Duration = period,
            RepeatBehavior = RepeatBehavior.Forever,
            BeginTime = -TimeSpan.FromTicks((long)(_random.NextDouble() * period.Ticks)),
        };

        var first = NextRandomUnit() * amplitude;
        animation.KeyFrames.Add(new SplineDoubleKeyFrame(first, KeyTime.FromPercent(0), spline));
        for (var i = 1; i < frameCount; i++)
        {
            animation.KeyFrames.Add(new SplineDoubleKeyFrame(
                NextRandomUnit() * amplitude,
                KeyTime.FromPercent((double)i / frameCount),
                spline));
        }

        // Close the loop on the starting value so the forever repeat has no seam.
        animation.KeyFrames.Add(new SplineDoubleKeyFrame(first, KeyTime.FromPercent(1), spline));

        Storyboard.SetTarget(animation, target);
        Storyboard.SetTargetProperty(animation, new PropertyPath(property));
        storyboard.Children.Add(animation);
    }

    /// <summary>
    /// Applies the line pose as a centered affine approximation of the yaw/pitch
    /// plane. WPF has no projection matrix on 2D elements, so foreshortening is
    /// expressed as a cosine scale plus a small shear to keep the tilt readable.
    /// </summary>
    private void ApplyPose(DepthPose pose, Size size)
    {
        var yaw = pose.YawDegrees * Math.PI / 180;
        var pitch = pose.PitchDegrees * Math.PI / 180;
        var centerX = size.Width / 2;
        var centerY = size.Height / 2;

        var transform = new TransformGroup();
        transform.Children.Add(new ScaleTransform(
            Math.Cos(yaw),
            Math.Cos(pitch),
            centerX,
            centerY));
        transform.Children.Add(new SkewTransform(
            pose.YawDegrees * 0.5,
            -pose.PitchDegrees * 0.5,
            centerX,
            centerY));

        // The transforms carry their own center; leave RenderTransformOrigin at
        // its default so the pivot is not applied twice.
        RenderTransform = transform;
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

    private double NextRandomUnit() => _random.NextDouble() * 2 - 1;

    private double NextJitter(double amplitude) =>
        amplitude <= 0 ? 0 : NextRandomUnit() * amplitude;
}
