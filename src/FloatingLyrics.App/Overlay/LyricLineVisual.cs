using System.Windows;
using System.Diagnostics;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Threading;
using FloatingLyrics.Core.Config;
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
    private readonly DispatcherTimer _motionTimer;
    private readonly Stopwatch _motionClock = new();
    private Image? _translationImage;
    private double _translationOpacity;
    private TranslateTransform? _floatTranslate;
    private RotateTransform? _floatRotate;
    private double _floatAmplitude;
    private double _floatPeriod = 1;
    private double _floatPhaseX;
    private double _floatPhaseY;
    private double _floatPhaseRotate;
    private double _shakeAmplitude;
    private double _shakePeriod = 0.1;
    private double[] _shakePhaseX = [];
    private double[] _shakePhaseY = [];
    private MotionMode _motionMode;
    private double[] _glyphFloatPeriod = [];
    private double[] _glyphFloatPhaseX = [];
    private double[] _glyphFloatPhaseY = [];
    private double _lineShakePhaseX;
    private double _lineShakePhaseY;
    private bool _hasFloat;
    private bool _hasShake;
    private bool _motionControllable;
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
        _motionTimer = new DispatcherTimer(DispatcherPriority.Render, Dispatcher)
        {
            Interval = TimeSpan.FromMilliseconds(33),
        };
        _motionTimer.Tick += OnMotionTick;
        Unloaded += (_, _) => StopMotion();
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
    /// Starts or stops the ambient float and shake motion. The clock is paused
    /// rather than reset, so resuming never snaps the glyphs back to rest.
    /// </summary>
    public void SetMotionEnabled(bool enabled)
    {
        if (!_motionControllable)
        {
            return;
        }

        enabled = enabled && SystemParameters.ClientAreaAnimation;
        if (enabled == _motionEnabled)
        {
            return;
        }

        if (enabled)
        {
            StartMotion();
        }
        else
        {
            StopMotion();
        }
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
        _floatTranslate = floatTranslate;
        _floatRotate = floatRotate;

        _floatAmplitude = Math.Clamp(_animation.FloatAmplitude, 0, 16);
        _shakeAmplitude = Math.Clamp(_animation.ShakeAmplitude, 0, 8);
        _motionMode = _animation.Mode;
        _hasFloat = _floatAmplitude > 0;
        _hasShake = _shakeAmplitude > 0
            && (_motionMode == MotionMode.WholeLine || _shakeTransforms.Count > 0);
        if (!_hasFloat && !_hasShake)
        {
            return;
        }

        _motionControllable = true;
        var speed = Math.Clamp(_animation.FloatSpeed, 0.2, 2.5);
        _floatPeriod =
            (MinFloatPeriodSeconds + _random.NextDouble() * (MaxFloatPeriodSeconds - MinFloatPeriodSeconds))
            / speed;
        _floatPhaseX = _random.NextDouble() * Math.Tau;
        _floatPhaseY = _random.NextDouble() * Math.Tau;
        _floatPhaseRotate = _random.NextDouble() * Math.Tau;

        _shakePeriod =
            (MinShakePeriodMs + _random.NextDouble() * (MaxShakePeriodMs - MinShakePeriodMs)) / 1000.0;
        _shakePhaseX = _shakeTransforms.Select(_ => _random.NextDouble() * Math.Tau).ToArray();
        _shakePhaseY = _shakeTransforms.Select(_ => _random.NextDouble() * Math.Tau).ToArray();
        _lineShakePhaseX = _random.NextDouble() * Math.Tau;
        _lineShakePhaseY = _random.NextDouble() * Math.Tau;

        if (_motionMode == MotionMode.PerCharacter)
        {
            _glyphFloatPeriod = new double[_shakeTransforms.Count];
            _glyphFloatPhaseX = new double[_shakeTransforms.Count];
            _glyphFloatPhaseY = new double[_shakeTransforms.Count];
            for (var i = 0; i < _shakeTransforms.Count; i++)
            {
                _glyphFloatPeriod[i] =
                    (MinFloatPeriodSeconds + _random.NextDouble() * (MaxFloatPeriodSeconds - MinFloatPeriodSeconds))
                    / speed;
                _glyphFloatPhaseX[i] = _random.NextDouble() * Math.Tau;
                _glyphFloatPhaseY[i] = _random.NextDouble() * Math.Tau;
            }
        }

        // Start immediately so a visible line never depends on a later
        // SetMotionEnabled call. Hidden/fullscreen paths stop it explicitly.
        StartMotion();
    }

    private void StartMotion()
    {
        if (_motionEnabled || !_motionControllable)
        {
            return;
        }

        _motionEnabled = true;
        _motionClock.Start();
        _motionTimer.Start();
        ApplyMotionFrame();
    }

    private void StopMotion()
    {
        _motionTimer.Stop();
        _motionClock.Stop();
        _motionEnabled = false;
    }

    private void OnMotionTick(object? sender, EventArgs e) => ApplyMotionFrame();

    private void ApplyMotionFrame()
    {
        if (!_motionEnabled || _floatTranslate is null || _floatRotate is null)
        {
            return;
        }

        var t = _motionClock.Elapsed.TotalSeconds;
        if (_motionMode == MotionMode.WholeLine)
        {
            var phase = Math.Tau * t / _floatPeriod;
            var floatX = _hasFloat ? _floatAmplitude * 0.6 * Math.Sin(phase + _floatPhaseX) : 0;
            var floatY = _hasFloat ? _floatAmplitude * Math.Sin(phase + _floatPhaseY) : 0;
            var shakeX = _hasShake ? _shakeAmplitude * ShakeNoise(t, _lineShakePhaseX) : 0;
            var shakeY = _hasShake ? _shakeAmplitude * ShakeNoise(t, _lineShakePhaseY) : 0;

            _floatTranslate.X = floatX + shakeX;
            _floatTranslate.Y = floatY + shakeY;
            _floatRotate.Angle =
                (_hasFloat ? FloatRotationAmplitude * Math.Sin(phase + _floatPhaseRotate) : 0)
                + (_hasShake ? _shakeAmplitude * 0.25 * ShakeNoise(t, _lineShakePhaseX + 1.3) : 0);
            return;
        }

        // Per-character mode: keep the sentence still and let every glyph
        // drift and tremble on its own clock.
        _floatTranslate.X = 0;
        _floatTranslate.Y = 0;
        _floatRotate.Angle = 0;

        for (var i = 0; i < _shakeTransforms.Count; i++)
        {
            var slowX = _hasFloat
                ? _floatAmplitude * 0.35 * Math.Sin(
                    Math.Tau * t / _glyphFloatPeriod[i] + _glyphFloatPhaseX[i])
                : 0;
            var slowY = _hasFloat
                ? _floatAmplitude * Math.Sin(
                    Math.Tau * t / _glyphFloatPeriod[i] + _glyphFloatPhaseY[i])
                : 0;
            var fastX = _hasShake
                ? _shakeAmplitude * ShakeNoise(t, _shakePhaseX[i])
                : 0;
            var fastY = _hasShake
                ? _shakeAmplitude * ShakeNoise(t, _shakePhaseY[i])
                : 0;

            _shakeTransforms[i].X = slowX + fastX;
            _shakeTransforms[i].Y = slowY + fastY;
        }
    }

    /// <summary>
    /// Two incommensurate sine frequencies produce a fast, non-repeating
    /// tremble instead of a smooth pendulum.
    /// </summary>
    private double ShakeNoise(double t, double phase)
    {
        var shakePhase = Math.Tau * t / _shakePeriod;
        var fastPhase = Math.Tau * t / (_shakePeriod * 0.57);
        return 0.65 * Math.Sin(shakePhase + phase)
            + 0.35 * Math.Sin(fastPhase + phase * 1.7);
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
