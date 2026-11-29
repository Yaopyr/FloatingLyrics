using System.Windows;
using System.Diagnostics;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Media.Media3D;
using System.Windows.Shapes;
using System.Windows.Threading;
using FloatingLyrics.App.Infrastructure;
using FloatingLyrics.Core.Config;
using FloatingLyrics.Core.Lyrics;
using Color = System.Windows.Media.Color;
using Image = System.Windows.Controls.Image;
using Point = System.Windows.Point;
using Size = System.Windows.Size;

namespace FloatingLyrics.App.Overlay;

/// <summary>
/// Lays out one lyric line as a row of baked glyph images (one per unit) inside a
/// transparent canvas and drives the per-unit pop animations, the 3D plane
/// projection, the floating drift and the per-glyph shake layers.
/// </summary>
public sealed class LyricLineVisual : Canvas
{
    private const double TranslationGap = 6;
    private const double FloatRotationAmplitude = 0.6;
    private const double MinFloatPeriodSeconds = 6;
    private const double MaxFloatPeriodSeconds = 12;
    private const double MinShakePeriodMs = 90;
    private const double MaxShakePeriodMs = 180;

    // A fully transparent Canvas can be ignored when the 3D visual host
    // computes its texture bounds. A 1/255 alpha background pins the full
    // plane rectangle so a flying-in glyph cannot rescale the whole texture.
    private static readonly System.Windows.Media.Brush PlaneBoundsBrush = CreatePlaneBoundsBrush();

    private readonly List<Image> _unitImages = [];
    private readonly List<double> _restingRotations = [];
    private readonly AnimationSettings _animation;
    private readonly Random _random = new();
    private readonly TextMeasurer _measurer = new();
    private readonly Canvas _motionLayer;
    private readonly List<TranslateTransform> _shakeTransforms = [];
    private readonly List<Canvas> _unitHosts = [];
    private readonly TranslateTransform _exitTranslate = new();
    private readonly ScaleTransform _exitScale = new(1, 1);
    private readonly DispatcherTimer _motionTimer;
    private readonly Stopwatch _motionClock = new();
    private double _motionTime;
    private double _lastMotionFrameTime;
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

        // Ambient motion is decorative, so the system-wide animation setting
        // gates the float/shake drift and every storyboard we would otherwise
        // start. The 3D projection is part of the line's static look and is
        // applied regardless.
        var motionAllowed = SystemParameters.ClientAreaAnimation;

        var dpi = style.DpiScale > 0
            ? style.DpiScale
            : VisualTreeHelper.GetDpi(this).PixelsPerDip;
        var padding = GlyphBitmapCache.ComputePadding(
            CreateGlyphStyle(style, style.BaseColor, style.FontSize, style.Weight, dpi));

        var floatRotate = new RotateTransform();
        var floatTranslate = new TranslateTransform();
        _motionLayer = new Canvas
        {
            ClipToBounds = false,
            IsHitTestVisible = false,
            RenderTransformOrigin = new Point(0.5, 0.5),
            RenderTransform = new TransformGroup
            {
                Children = { floatRotate, floatTranslate, _exitTranslate, _exitScale },
            },
        };

        // First pass: measure every unit and derive its advance from the
        // leading space plus the glyph box only. The baked bitmap's transparent
        // glow/outline padding stays out of the advance so that padding can
        // overlap instead of widening every line.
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

        var pose = _animation.Perspective3D
            ? PerspectiveLayout.Resolve(
                _animation.PerspectiveYawMax,
                _animation.PerspectivePitchMax,
                _animation.PerspectiveRollMax,
                _animation.PerspectiveStrength,
                _animation.Direction,
                0.35 + _random.NextDouble() * 0.65,
                NextRandomUnit(),
                NextRandomUnit())
            : default;

        // Second pass: place the hosts cumulatively on the plain advances. The
        // whole row is projected later as a single 3D plane, so each glyph keeps
        // its natural size and adjacent glow/outline padding can overlap.
        var cursor = 0.0;
        var slots = new List<(Canvas Host, double Left, double Top)>(unitCount);

        for (var i = 0; i < unitCount; i++)
        {
            var image = new Image
            {
                Source = cache.Get(line.Units[i].Text, glyphStyles[i]),
                Width = metricsList[i].Width + padding * 2,
                Height = baseHeights[i],
                Stretch = Stretch.Fill,
                Opacity = 0,
                IsHitTestVisible = false,
            };

            var shake = new TranslateTransform();
            var host = new Canvas
            {
                Width = image.Width,
                Height = baseHeights[i],
                Opacity = 1,
                IsHitTestVisible = false,
                RenderTransform = shake,
            };

            // The leading space offsets the image inside the host; the glyph
            // box keeps its transparent padding while Pop only animates its
            // RenderTransform and Opacity.
            Canvas.SetLeft(image, spaceWidths[i]);
            Canvas.SetTop(image, 0);
            host.Children.Add(image);

            slots.Add((
                host,
                cursor + NextJitter(animation.JitterPixels),
                NextJitter(animation.JitterPixels)));
            _motionLayer.Children.Add(host);
            _unitHosts.Add(host);
            _shakeTransforms.Add(shake);

            _unitImages.Add(image);
            _restingRotations.Add(NextJitter(animation.JitterDegrees));

            cursor += advanceWidths[i];
        }

        var glyphHeight = padding * 2;
        foreach (var height in baseHeights)
        {
            glyphHeight = Math.Max(glyphHeight, height);
        }

        var translationTop = glyphHeight + TranslationGap;
        var translationWidth = 0.0;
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
            translationWidth = image.Width;
            _motionLayer.Children.Add(image);

            _translationImage = image;
            _translationOpacity = Math.Clamp(translation.Opacity, 0, 1);
        }

        var layoutWidth = Math.Max(totalAdvance + padding * 2, translationWidth);
        var layoutHeight = _translationImage is not null
            ? translationTop + _translationImage.Height
            : glyphHeight;

        // The plane is the texture behind the 3D quad, so it must cover the
        // exit animations; otherwise the Viewport2DVisual3D texture clips them.
        // This margin belongs to the texture only, not to ContentSize, so the
        // window padding hides it and font-budget sizing stays untouched.
        // Cover the largest pop fly-in (120 DIP) so it stays inside the texture.
        const double exitMargin = 112;
        var exitMarginX = _animation.Perspective3D ? exitMargin : 0;
        var exitMarginY = _animation.Perspective3D ? exitMargin : 0;
        var floatMargin = Math.Clamp(_animation.FloatAmplitude, 0, 16);
        var shakeMargin = Math.Clamp(_animation.ShakeAmplitude, 0, 8);
        var motionMarginX = motionAllowed
            ? floatMargin * 0.6 + shakeMargin + 4 + layoutWidth * 0.012
            : 0;
        var motionMarginY = motionAllowed
            ? floatMargin + shakeMargin + 4 + layoutHeight * 0.012
            : 0;
        var planeMarginX = motionMarginX + exitMarginX;
        var planeMarginY = motionMarginY + exitMarginY;
        var planeWidth = layoutWidth + planeMarginX * 2;
        var planeHeight = layoutHeight + planeMarginY * 2;

        var plane = new Canvas
        {
            Width = planeWidth,
            Height = planeHeight,

            // Viewport2DVisual3D maps the hosted visual's bounds onto the quad.
            // A nearly transparent background pins the full plane size and
            // keeps glyphs at 1:1 scale, even while a pop animation temporarily
            // moves a glyph outside the text's resting ink bounds.
            Background = PlaneBoundsBrush,
            ClipToBounds = false,
            IsHitTestVisible = false,
        };
        _motionLayer.Width = layoutWidth;
        _motionLayer.Height = layoutHeight;
        Canvas.SetLeft(_motionLayer, planeMarginX);
        Canvas.SetTop(_motionLayer, planeMarginY);
        plane.Children.Add(_motionLayer);

        foreach (var (host, left, top) in slots)
        {
            Canvas.SetLeft(host, left);
            Canvas.SetTop(host, top);
        }

        if (_translationImage is not null)
        {
            Canvas.SetLeft(_translationImage, Math.Max(0, (layoutWidth - _translationImage.Width) / 2));
            Canvas.SetTop(_translationImage, translationTop);
        }

        // Content bounds drive ContentSize, window placement and font-budget
        // scaling. The plane texture is larger by the symmetric exit margin,
        // which only feeds the viewport so exit motion can extend into the
        // window padding.
        var contentBounds = _animation.Perspective3D
            ? new Rect(
                -motionMarginX,
                -motionMarginY,
                layoutWidth + motionMarginX * 2,
                layoutHeight + motionMarginY * 2)
            : new Rect(0, 0, planeWidth, planeHeight);
        var projection = _animation.Perspective3D
            ? PerspectiveProjection.CreateMatrix(
                layoutWidth,
                layoutHeight,
                layoutWidth,
                planeWidth,
                planeHeight,
                pose)
            : Matrix3D.Identity;
        var contentProjected = PerspectiveProjection.ProjectBounds(projection, contentBounds);
        var planeProjected = _animation.Perspective3D
            ? PerspectiveProjection.ProjectBounds(
                projection,
                new Rect(-planeMarginX, -planeMarginY, planeWidth, planeHeight))
            : contentProjected;
        const double safety = 4;
        var contentSize = new Size(
            contentProjected.Width + safety * 2,
            contentProjected.Height + safety * 2);

        if (_animation.Perspective3D)
        {
            // WPF 2D elements cannot take a projection matrix, so the plane is
            // hosted on a 3D quad and the matrix is applied as the quad's
            // transform. Shifting the quad into content-local coordinates keeps
            // the symmetric exit margin from changing the content's projected
            // shape: the content center is the plane center, so the pose still
            // rotates around the plane center.
            var renderTransform = Matrix3D.Identity;
            renderTransform.Translate(new Vector3D(-planeMarginX, -planeMarginY, 0));
            renderTransform.Append(projection);

            var viewport = CreateProjectedViewport(
                plane,
                renderTransform,
                planeProjected.Size,
                planeProjected.Left,
                planeProjected.Top);
            Canvas.SetLeft(viewport, safety - (contentProjected.Left - planeProjected.Left));
            Canvas.SetTop(viewport, safety - (contentProjected.Top - planeProjected.Top));
            Children.Add(viewport);
        }
        else
        {
            Canvas.SetLeft(plane, safety - contentProjected.Left);
            Canvas.SetTop(plane, safety - contentProjected.Top);
            Children.Add(plane);
        }

        ContentSize = contentSize;
        Width = contentSize.Width;
        Height = contentSize.Height;

        if (motionAllowed)
        {
            BuildMotion(floatTranslate, floatRotate);
        }
    }

    /// <summary>
    /// Hosts the flat plane on a 3D quad. The transform carries the yaw, pitch,
    /// roll and the M34 perspective, giving the whole line real
    /// near-large/far-small foreshortening, while the camera shifts the
    /// projected local pixels into the viewport.
    /// </summary>
    private static Viewport3D CreateProjectedViewport(
        Canvas plane,
        Matrix3D transform,
        Size viewportSize,
        double offsetX,
        double offsetY)
    {
        var width = plane.Width;
        var height = plane.Height;
        var geometry = new MeshGeometry3D
        {
            Positions = new Point3DCollection
            {
                new(0, 0, 0),
                new(width, 0, 0),
                new(width, height, 0),
                new(0, height, 0),
            },
            TextureCoordinates = new PointCollection
            {
                new(0, 0),
                new(1, 0),
                new(1, 1),
                new(0, 1),
            },
            TriangleIndices = new Int32Collection { 0, 2, 1, 0, 3, 2 },
        };

        var material = new DiffuseMaterial(System.Windows.Media.Brushes.White);
        Viewport2DVisual3D.SetIsVisualHostMaterial(material, true);

        // The quad transform already produced the final perspective-divided
        // pixel coordinates, so the camera only maps those pixels onto NDC.
        // A constant z keeps the flat quad clear of depth and near-plane
        // clipping; the view pushes the quad in front of the camera.
        var projection = Matrix3D.Identity;
        projection.M11 = 2 / viewportSize.Width;
        projection.M22 = -2 / viewportSize.Height;
        projection.M33 = 0;
        projection.OffsetX = -1;
        projection.OffsetY = 1;
        projection.OffsetZ = 0.5;

        var view = Matrix3D.Identity;
        view.Translate(new Vector3D(-offsetX, -offsetY, -10000));

        var viewport = new Viewport3D
        {
            Width = viewportSize.Width,
            Height = viewportSize.Height,
            IsHitTestVisible = false,
            ClipToBounds = true,
            Camera = new MatrixCamera
            {
                ViewMatrix = view,
                ProjectionMatrix = projection,
            },
        };
        viewport.Children.Add(new ModelVisual3D
        {
            Content = new AmbientLight(Color.FromRgb(255, 255, 255)),
        });
        viewport.Children.Add(new Viewport2DVisual3D
        {
            Geometry = geometry,
            Material = material,
            Visual = plane,
            Transform = new MatrixTransform3D(transform),
        });

        return viewport;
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

    /// <summary>
    /// Plays the configured exit animation and returns the total milliseconds
    /// after which the host window can be closed. <see cref="ExitEffect.Fade"/>
    /// returns 0 and leaves the fade to the window.
    /// </summary>
    public int PlayExitAnimation(ExitEffect effect, int durationMs)
    {
        SetMotionEnabled(false);
        if (effect == ExitEffect.Fade)
        {
            return 0;
        }

        var ms = Math.Max(100, durationMs);
        var duration = TimeSpan.FromMilliseconds(ms);
        var ease = new QuadraticEase { EasingMode = EasingMode.EaseOut };

        if (effect == ExitEffect.FloatUp)
        {
            _exitTranslate.BeginAnimation(
                TranslateTransform.YProperty,
                new DoubleAnimation(-48, duration) { EasingFunction = ease });
            _motionLayer.BeginAnimation(
                OpacityProperty,
                new DoubleAnimation(0, duration) { EasingFunction = ease });
            return ms;
        }

        if (effect == ExitEffect.Shrink)
        {
            _exitScale.BeginAnimation(
                ScaleTransform.ScaleXProperty,
                new DoubleAnimation(0.15, duration) { EasingFunction = ease });
            _exitScale.BeginAnimation(
                ScaleTransform.ScaleYProperty,
                new DoubleAnimation(0.15, duration) { EasingFunction = ease });
            _motionLayer.BeginAnimation(
                OpacityProperty,
                new DoubleAnimation(0, duration) { EasingFunction = ease });
            return ms;
        }

        if (_unitHosts.Count == 0)
        {
            _motionLayer.BeginAnimation(
                OpacityProperty,
                new DoubleAnimation(0, duration) { EasingFunction = ease });
            return ms;
        }

        var total = ms;
        _translationImage?.BeginAnimation(
            OpacityProperty,
            new DoubleAnimation(0, duration) { EasingFunction = ease });
        for (var i = 0; i < _unitHosts.Count; i++)
        {
            var host = _unitHosts[i];
            var shake = _shakeTransforms[i];
            var exit = new TransformGroup();
            exit.Children.Add(shake);
            var move = new TranslateTransform();
            var scale = new ScaleTransform(1, 1, host.Width / 2, host.Height / 2);
            var rotate = new RotateTransform(0, host.Width / 2, host.Height / 2);
            exit.Children.Add(move);
            exit.Children.Add(scale);
            exit.Children.Add(rotate);
            host.RenderTransform = exit;

            int delay;
            double dx;
            double dy;
            double targetScale;
            double targetAngle;
            var opacityMs = ms;

            if (effect == ExitEffect.ReversePerCharacter)
            {
                var step = Math.Max(20, ms / Math.Max(2, _unitHosts.Count * 2));
                delay = (_unitHosts.Count - 1 - i) * step;
                opacityMs = Math.Max(100, ms / 2);
                dx = 0;
                dy = -8;
                targetScale = 0.7;
                targetAngle = 0;
                total = Math.Max(total, delay + opacityMs);
            }
            else if (effect == ExitEffect.Dust)
            {
                delay = _random.Next(0, 121);
                dx = NextRandomUnit() * 35;
                dy = -30 - _random.NextDouble() * 70;
                targetScale = 0.12;
                targetAngle = NextRandomUnit() * 65;
                total = Math.Max(total, delay + ms + 50);
            }
            else
            {
                delay = _random.Next(0, 81);
                dx = NextRandomUnit() * 55;
                dy = NextRandomUnit() * 40;
                targetScale = 0.55;
                targetAngle = NextRandomUnit() * 30;
                total = Math.Max(total, delay + ms);
            }

            Animate(move, TranslateTransform.XProperty, dx, duration, delay);
            Animate(move, TranslateTransform.YProperty, dy, duration, delay);
            Animate(scale, ScaleTransform.ScaleXProperty, targetScale, duration, delay);
            Animate(scale, ScaleTransform.ScaleYProperty, targetScale, duration, delay);
            Animate(rotate, RotateTransform.AngleProperty, targetAngle, duration, delay);
            host.BeginAnimation(
                OpacityProperty,
                new DoubleAnimation(0, TimeSpan.FromMilliseconds(opacityMs))
                {
                    BeginTime = TimeSpan.FromMilliseconds(delay),
                    EasingFunction = ease,
                });
        }

        if (effect == ExitEffect.Dust)
        {
            SpawnDust(ms, ease);
        }

        return total + 40;
    }

    private void SpawnDust(int durationMs, IEasingFunction ease)
    {
        var layer = new Canvas
        {
            Width = ContentSize.Width,
            Height = ContentSize.Height,
            IsHitTestVisible = false,
        };

        for (var i = 0; i < 22; i++)
        {
            var dot = new Ellipse
            {
                Width = 2,
                Height = 2,
                Fill = new SolidColorBrush(Color.FromArgb(190, 255, 255, 255)),
                IsHitTestVisible = false,
            };
            Canvas.SetLeft(dot, _random.NextDouble() * ContentSize.Width);
            Canvas.SetTop(dot, _random.NextDouble() * ContentSize.Height);
            var move = new TranslateTransform();
            dot.RenderTransform = move;
            layer.Children.Add(dot);

            var delay = _random.Next(0, 121);
            Animate(move, TranslateTransform.XProperty, NextRandomUnit() * 45, TimeSpan.FromMilliseconds(durationMs), delay);
            Animate(move, TranslateTransform.YProperty, -30 - _random.NextDouble() * 80, TimeSpan.FromMilliseconds(durationMs), delay);
            dot.BeginAnimation(
                OpacityProperty,
                new DoubleAnimation(0, TimeSpan.FromMilliseconds(durationMs))
                {
                    BeginTime = TimeSpan.FromMilliseconds(delay),
                    EasingFunction = ease,
                });
        }

        Children.Add(layer);
    }

    private static void Animate(
        Animatable target,
        DependencyProperty property,
        double to,
        TimeSpan duration,
        int delayMs)
    {
        target.BeginAnimation(
            property,
            new DoubleAnimation(to, duration)
            {
                BeginTime = TimeSpan.FromMilliseconds(delayMs),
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
        _lastMotionFrameTime = _motionClock.Elapsed.TotalSeconds;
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

        // Advance by the frame delta instead of the absolute stopwatch time.
        // A UI-thread stall (settings window, 3D texture upload, GC) would
        // otherwise jump the sine phases and visibly twitch the line. Capping
        // the step keeps the motion continuous; the phase slows briefly.
        var now = _motionClock.Elapsed.TotalSeconds;
        var delta = now - _lastMotionFrameTime;
        _lastMotionFrameTime = now;
        if (delta < 0)
        {
            delta = 0;
        }
        else if (delta > 0.06)
        {
            if (delta > 0.12)
            {
                AppLog.Warn($"Lyric motion frame gap {delta * 1000:0} ms.");
            }

            delta = 0.06;
        }

        _motionTime += delta;
        var t = _motionTime;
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

    private static System.Windows.Media.Brush CreatePlaneBoundsBrush()
    {
        var brush = new SolidColorBrush(Color.FromArgb(1, 0, 0, 0));
        brush.Freeze();
        return brush;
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
