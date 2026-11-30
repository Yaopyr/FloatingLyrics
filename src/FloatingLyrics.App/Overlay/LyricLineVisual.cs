using System.Windows;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Windows.Controls;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Media.Imaging;
using System.Windows.Media.Media3D;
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
    private const double DustMarginDip = 180;
    private const double DustMaxSeconds = 2.1;

    // The dust loop follows the compositor but is gated to at most 60 FPS.
    private const double MaxFrameRate = 60.0;

    // A fully transparent Canvas can be ignored when the 3D visual host
    // computes its texture bounds. A 1/255 alpha background pins the full
    // plane rectangle so a flying-in glyph cannot rescale the whole texture.
    private static readonly System.Windows.Media.Brush PlaneBoundsBrush = CreatePlaneBoundsBrush();

    private readonly List<Image> _unitImages = [];
    private readonly List<double> _restingRotations = [];
    private readonly AnimationSettings _animation;

    // 3D lines are hosted on a Viewport2DVisual3D, whose texture is rasterized
    // at roughly one texel per DIP and then bilinear-sampled (and magnified by
    // the perspective pose). Building the plane at 2x DIP doubles the texel
    // density so neither resample can soften the glyphs; the quad transform
    // scales the projection back down, keeping the on-screen layout unchanged.
    private readonly double _textureScale;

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
    private Window? _dustWindow;
    private Image? _dustImage;
    private int _dustPreparedWidth;
    private int _dustPreparedHeight;
    private EventHandler? _dustRendering;
    private double _dustNextFrameSeconds;
    private Stopwatch? _dustClock;
    private WriteableBitmap? _dustBitmap;
    private byte[]? _dustFrame;
    private byte[]? _dustSnapshot;
    private List<DustParticle>? _dustParticles;
    private int _dustSnapshotWidth;
    private int _dustSnapshotHeight;
    private double _dustDpr;
    private Window? _dustHostWindow;
    private bool _dustFollowMotion;
    private MotionMode _dustMotionMode;
    private double _dustBaseFloatX;
    private double _dustBaseFloatY;
    private double[]? _dustBaseGlyphX;
    private double[]? _dustBaseGlyphY;
    private double[]? _dustShiftX;
    private double[]? _dustShiftY;
    private bool _dustPrepared;
    private Canvas? _plane;
    private Matrix3D _dustProjection;
    private bool _hasDustProjection;
    private double _dustPlaneProjectedLeft;
    private double _dustPlaneProjectedTop;
    private double _dustViewportLeft;
    private double _dustViewportTop;
    private Rect _dustContentPlane;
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
        Unloaded += (_, _) =>
        {
            StopMotion();
            StopDust();
        };
        ClipToBounds = false;
        IsHitTestVisible = false;
        Opacity = Math.Clamp(style.Opacity, 0, 1);

        // Ambient motion is decorative, so the system-wide animation setting
        // gates the float/shake drift and every storyboard we would otherwise
        // start. The 3D projection is part of the line's static look and is
        // applied regardless.
        var motionAllowed = SystemParameters.ClientAreaAnimation;
        _textureScale = _animation.Perspective3D ? 2.0 : 1.0;
        var textureScale = _textureScale;

        var dpi = style.DpiScale > 0
            ? style.DpiScale
            : VisualTreeHelper.GetDpi(this).PixelsPerDip;
        var padding = GlyphBitmapCache.ComputePadding(
            CreateGlyphStyle(style, style.BaseColor, style.FontSize * textureScale, style.Weight, dpi));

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
        var glyphBitmaps = new BitmapSource[unitCount];
        var spaceWidths = new double[unitCount];
        var advanceWidths = new double[unitCount];
        var baseHeights = new double[unitCount];
        var totalAdvance = 0.0;

        for (var i = 0; i < unitCount; i++)
        {
            var unit = line.Units[i];
            var glyphStyle = CreateGlyphStyle(
                style,
                GetUnitColor(style, i),
                style.FontSize * textureScale,
                style.Weight,
                dpi);
            var metrics = _measurer.Measure(unit.Text, glyphStyle);
            var spaceWidth = unit.SpaceBefore ? _measurer.Measure(" ", glyphStyle).Width : 0;
            var bitmap = cache.Get(unit.Text, glyphStyle);

            glyphBitmaps[i] = bitmap;
            spaceWidths[i] = spaceWidth;
            advanceWidths[i] = spaceWidth + metrics.Width;

            // Size the image by its device pixels over the bake DPI so one
            // texel maps to one screen pixel; deriving it from the DIP metric
            // would stretch the bitmap by up to a pixel and soften every edge.
            baseHeights[i] = bitmap.Height;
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
                Source = glyphBitmaps[i],
                Width = glyphBitmaps[i].Width,
                Height = glyphBitmaps[i].Height,
                Stretch = Stretch.Fill,
                Opacity = 0,
                IsHitTestVisible = false,
            };
            var shake = new TranslateTransform();
            var host = new Canvas
            {
                Width = image.Width,
                Height = image.Height,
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
                cursor + NextJitter(animation.JitterPixels) * textureScale,
                NextJitter(animation.JitterPixels) * textureScale));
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

        var translationTop = glyphHeight + TranslationGap * textureScale;
        var translationWidth = 0.0;
        if (translation is not null && !string.IsNullOrWhiteSpace(line.Translation))
        {
            var translationFontSize = Math.Max(
                8,
                style.FontSize * Math.Max(0.1, translation.Scale) * textureScale);
            var glyphStyle = CreateGlyphStyle(
                style,
                style.BaseColor,
                translationFontSize,
                FontWeights.Normal,
                dpi);
            var translationBitmap = cache.Get(line.Translation, glyphStyle);
            var image = new Image
            {
                Source = translationBitmap,
                Width = translationBitmap.Width,
                Height = translationBitmap.Height,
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
        var exitMargin = 112 * textureScale;
        var exitMarginX = _animation.Perspective3D ? exitMargin : 0;
        var exitMarginY = _animation.Perspective3D ? exitMargin : 0;
        var floatMargin = Math.Clamp(_animation.FloatAmplitude, 0, 16) * textureScale;
        var shakeMargin = Math.Clamp(_animation.ShakeAmplitude, 0, 8) * textureScale;
        var motionMarginX = motionAllowed
            ? floatMargin * 0.6 + shakeMargin + 4 * textureScale + layoutWidth * 0.012
            : 0;
        var motionMarginY = motionAllowed
            ? floatMargin + shakeMargin + 4 * textureScale + layoutHeight * 0.012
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

        // The projection works in texture-scale units; the content size and
        // the window stay in DIPs.
        var contentSize = new Size(
            contentProjected.Width / textureScale + safety * 2,
            contentProjected.Height / textureScale + safety * 2);

        _plane = plane;
        if (_animation.Perspective3D)
        {
            // WPF 2D elements cannot take a projection matrix, so the plane is
            // hosted on a 3D quad and the matrix is applied as the quad's
            // transform. Shifting the quad into content-local coordinates keeps
            // the symmetric exit margin from changing the content's projected
            // shape: the content center is the plane center, so the pose still
            // rotates around the plane center. The trailing scale maps the
            // 2x texture back to DIPs, so the hosted texture carries twice the
            // texel density without changing the on-screen size.
            var renderTransform = Matrix3D.Identity;
            renderTransform.Translate(new Vector3D(-planeMarginX, -planeMarginY, 0));
            renderTransform.Append(projection);
            if (textureScale != 1)
            {
                var inverse = 1 / textureScale;
                renderTransform.Append(new Matrix3D(
                    inverse, 0, 0, 0,
                    0, inverse, 0, 0,
                    0, 0, 1, 0,
                    0, 0, 0, 1));
            }

            var viewport = CreateProjectedViewport(
                plane,
                renderTransform,
                new Size(
                    planeProjected.Width / textureScale,
                    planeProjected.Height / textureScale),
                planeProjected.Left / textureScale,
                planeProjected.Top / textureScale);
            Canvas.SetLeft(
                viewport,
                safety - (contentProjected.Left - planeProjected.Left) / textureScale);
            Canvas.SetTop(
                viewport,
                safety - (contentProjected.Top - planeProjected.Top) / textureScale);
            Children.Add(viewport);

            // Remember the plane-to-window mapping so the dust exit can
            // reproduce the projected look from a fast 2D plane snapshot.
            _dustProjection = renderTransform;
            _hasDustProjection = true;
            _dustPlaneProjectedLeft = planeProjected.Left / textureScale;
            _dustPlaneProjectedTop = planeProjected.Top / textureScale;
            _dustViewportLeft = Canvas.GetLeft(viewport);
            _dustViewportTop = Canvas.GetTop(viewport);
            _dustContentPlane = new Rect(
                contentBounds.X + planeMarginX,
                contentBounds.Y + planeMarginY,
                contentBounds.Width,
                contentBounds.Height);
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
            animate,
            _textureScale);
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
    /// Creates and shows the particle overlay while the line window is still
    /// transparent, so the exit only has to swap in the particle bitmap.
    /// </summary>
    public void PrepareDustExit()
    {
        if (_dustPrepared)
        {
            return;
        }

        _dustPrepared = true;
        var window = Window.GetWindow(this);
        if (window?.Content is not FrameworkElement root
            || root.ActualWidth < 1
            || root.ActualHeight < 1)
        {
            return;
        }

        var dpr = Math.Clamp(VisualTreeHelper.GetDpi(this).DpiScaleX, 1, 2);
        var width = (int)Math.Ceiling(root.ActualWidth * dpr);
        var height = (int)Math.Ceiling(root.ActualHeight * dpr);
        if (width < 2 || height < 2)
        {
            return;
        }

        var margin = (int)Math.Ceiling(DustMarginDip * dpr);
        var overlayWidth = width + margin * 2;
        var overlayHeight = height + margin * 2;
        var placeholder = new WriteableBitmap(1, 1, 96, 96, PixelFormats.Pbgra32, null);
        placeholder.WritePixels(new Int32Rect(0, 0, 1, 1), new byte[4], 4, 0);
        var dust = CreateDustWindow(dpr, overlayWidth, overlayHeight, out var image);
        image.Source = placeholder;
        dust.Opacity = window.Opacity;
        dust.Left = window.Left - DustMarginDip;
        dust.Top = window.Top - DustMarginDip;
        dust.Show();
        _dustWindow = dust;
        _dustImage = image;
        _dustPreparedWidth = overlayWidth;
        _dustPreparedHeight = overlayHeight;
    }

    /// <summary>
    /// Plays the configured exit animation and returns the total milliseconds
    /// after which the host window can be closed. <see cref="ExitEffect.Fade"/>
    /// returns 0 and leaves the fade to the window.
    /// </summary>
    public int PlayExitAnimation(ExitEffect effect, int durationMs)
    {
        // Dust keeps the ambient float/shake running so the line drifts while
        // it crumbles; every other exit freezes the line first.
        if (effect != ExitEffect.Dust)
        {
            SetMotionEnabled(false);
        }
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
                new DoubleAnimation(-48 * _textureScale, duration) { EasingFunction = ease });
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

        if (effect == ExitEffect.Dust)
        {
            return PlayDustExit();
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
                dy = -8 * _textureScale;
                targetScale = 0.7;
                targetAngle = 0;
                total = Math.Max(total, delay + opacityMs);
            }
            else
            {
                delay = _random.Next(0, 81);
                dx = NextRandomUnit() * 55 * _textureScale;
                dy = NextRandomUnit() * 40 * _textureScale;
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

        return total + 40;
    }

    private int PlayDustExit()
    {
        if (!SystemParameters.ClientAreaAnimation)
        {
            // Reduced motion: drop the line in one UI update instead of fading.
            foreach (UIElement child in Children)
            {
                child.Visibility = Visibility.Collapsed;
            }

            return 0;
        }

        var window = Window.GetWindow(this);
        if (window is null || ActualWidth < 1 || ActualHeight < 1)
        {
            return FadeDustFallback();
        }

        var dpi = VisualTreeHelper.GetDpi(this);
        var dpr = Math.Clamp(dpi.DpiScaleX, 1, 2);

        // A 2D window root renders in a couple of milliseconds, but the 3D
        // viewport is slow in software and cannot be rendered to a bitmap
        // without breaking its own live texture. The 3D exit therefore captures
        // the flat plane and rebuilds the projected look with the same matrix.
        var root = window.Content as FrameworkElement;
        byte[]? snapshot = null;
        var snapshotWidth = 0;
        var snapshotHeight = 0;
        var snapshotBakesLineOpacity = true;

        if (root is null || root.ActualWidth < 1 || root.ActualHeight < 1)
        {
            return FadeDustFallback();
        }

        snapshotWidth = (int)Math.Ceiling(root.ActualWidth * dpr);
        snapshotHeight = (int)Math.Ceiling(root.ActualHeight * dpr);
        if (snapshotWidth < 2 || snapshotHeight < 2)
        {
            return FadeDustFallback();
        }

        if (!_hasDustProjection
            || _plane is null
            || !TryRenderProjectedDust(root, dpr, snapshotWidth, snapshotHeight, out snapshot))
        {
            try
            {
                var bitmap = new RenderTargetBitmap(
                    snapshotWidth,
                    snapshotHeight,
                    96 * dpr,
                    96 * dpr,
                    PixelFormats.Pbgra32);
                bitmap.Render(root);
                snapshot = new byte[snapshotWidth * snapshotHeight * 4];
                bitmap.CopyPixels(snapshot, snapshotWidth * 4, 0);
            }
            catch
            {
                return FadeDustFallback();
            }
        }
        else
        {
            // The plane snapshot does not include the line's own opacity.
            snapshotBakesLineOpacity = false;
        }

        var block = Math.Max(
            2,
            (int)Math.Ceiling(Math.Sqrt((double)snapshotWidth * snapshotHeight / 12000)));
        var particles = new List<DustParticle>(4096);
        var maxEnd = 0.0;
        var inkMinX = int.MaxValue;
        var inkMaxX = int.MinValue;
        for (var y = 0; y < snapshotHeight; y += block)
        {
            var height = Math.Min(block, snapshotHeight - y);
            for (var x = 0; x < snapshotWidth; x += block)
            {
                var width = Math.Min(block, snapshotWidth - x);
                if (!HasVisiblePixels(snapshot, snapshotWidth, x, y, width, height))
                {
                    continue;
                }

                inkMinX = Math.Min(inkMinX, x);
                inkMaxX = Math.Max(inkMaxX, x + width);
                var delay = 0.52 * (x / (double)snapshotWidth) + _random.NextDouble() * 0.18;
                var life = 1.1 + _random.NextDouble() * 0.3;
                particles.Add(new DustParticle
                {
                    SourceX = x,
                    SourceY = y,
                    SourceWidth = width,
                    SourceHeight = height,
                    X = x,
                    Y = y,
                    VelocityX = 12 + _random.NextDouble() * 26,
                    VelocityY = -12 + _random.NextDouble() * 20,
                    AccelerationX = 35 + _random.NextDouble() * 50,
                    AccelerationY = -38 + _random.NextDouble() * 26,
                    Phase = _random.NextDouble() * Math.Tau,
                    Delay = delay,
                    Life = life,
                });
                maxEnd = Math.Max(maxEnd, delay + life);
            }
        }

        if (particles.Count == 0)
        {
            return FadeDustFallback();
        }

        // The line keeps drifting during the dissolution. Remember where each
        // glyph was when the snapshot was taken so the particles can follow
        // the live float/shake instead of freezing with the bitmap. The rest
        // snapshot is motion-free, so its baseline is zero.
        var glyphCount = _unitHosts.Count;
        _dustFollowMotion = _motionControllable && _motionEnabled && glyphCount > 0;
        _dustMotionMode = _motionMode;
        if (_dustFollowMotion)
        {
            _dustBaseFloatX = _floatTranslate?.X ?? 0;
            _dustBaseFloatY = _floatTranslate?.Y ?? 0;
            _dustBaseGlyphX = new double[glyphCount];
            _dustBaseGlyphY = new double[glyphCount];
            _dustShiftX = new double[glyphCount];
            _dustShiftY = new double[glyphCount];
            var copy = Math.Min(glyphCount, _shakeTransforms.Count);
            for (var i = 0; i < copy; i++)
            {
                _dustBaseGlyphX[i] = _shakeTransforms[i].X;
                _dustBaseGlyphY[i] = _shakeTransforms[i].Y;
            }

            if (_dustMotionMode == MotionMode.PerCharacter && inkMaxX > inkMinX)
            {
                AssignParticleGlyphs(particles, inkMinX, inkMaxX, glyphCount);
            }
        }

        var margin = (int)Math.Ceiling(DustMarginDip * dpr);
        var overlayWidth = snapshotWidth + margin * 2;
        var overlayHeight = snapshotHeight + margin * 2;
        var bitmapWidth = overlayWidth;
        var bitmapHeight = overlayHeight;
        var frame = new byte[bitmapWidth * bitmapHeight * 4];
        var writeable = new WriteableBitmap(
            bitmapWidth,
            bitmapHeight,
            96,
            96,
            PixelFormats.Pbgra32,
            null);

        // The window may already be on screen, fully transparent, from the
        // preparation pass. Reusing it avoids a ~20 ms first-show stall right
        // at the exit.
        var reusePrepared = _dustWindow is not null
            && _dustImage is not null
            && _dustPreparedWidth == overlayWidth
            && _dustPreparedHeight == overlayHeight;
        Window dust;
        Image image;
        if (reusePrepared)
        {
            dust = _dustWindow!;
            image = _dustImage!;
            image.Source = writeable;
        }
        else
        {
            if (_dustWindow is not null)
            {
                _dustWindow.Content = null;
                _dustWindow.Close();
                _dustWindow = null;
                _dustImage = null;
            }

            dust = CreateDustWindow(dpr, overlayWidth, overlayHeight, out image);
            image.Source = writeable;
        }

        // A root snapshot already bakes in the line's own opacity; the plane
        // snapshot does not, so the overlay applies both factors there.
        dust.Opacity = snapshotBakesLineOpacity ? window.Opacity : Opacity * window.Opacity;

        for (var i = 0; i < particles.Count; i++)
        {
            particles[i].X += margin;
            particles[i].Y += margin;
        }

        _dustWindow = dust;
        _dustImage = image;
        _dustHostWindow = window;
        _dustBitmap = writeable;
        _dustFrame = frame;
        _dustSnapshot = snapshot;
        _dustParticles = particles;
        _dustSnapshotWidth = snapshotWidth;
        _dustSnapshotHeight = snapshotHeight;
        _dustDpr = dpr;
        _dustClock = Stopwatch.StartNew();
        _dustNextFrameSeconds = 0;

        AlignDustWindow();

        ComposeDustFrame(0);
        writeable.WritePixels(
            new Int32Rect(0, 0, bitmapWidth, bitmapHeight),
            frame,
            bitmapWidth * 4,
            0);
        if (!reusePrepared)
        {
            dust.Show();
        }

        foreach (UIElement child in Children)
        {
            child.Visibility = Visibility.Collapsed;
        }

        // DispatcherTimer is quantized to the ~15.6 ms system tick, which
        // halves the effective rate; drive the dust from the compositor and
        // gate it to 60 FPS instead.
        _dustRendering = (_, _) => OnDustFrame();
        CompositionTarget.Rendering += _dustRendering;
        return (int)Math.Min(2100, Math.Ceiling(maxEnd * 1000));
    }

    private void OnDustFrame()
    {
        if (_dustClock is null || _dustBitmap is null || _dustFrame is null)
        {
            StopDust();
            return;
        }

        var elapsed = _dustClock.Elapsed.TotalSeconds;
        if (elapsed >= DustMaxSeconds)
        {
            StopDust();
            return;
        }

        if (elapsed < _dustNextFrameSeconds)
        {
            return;
        }

        // A small tolerance keeps a 60 Hz compositor from skipping every
        // other frame when its interval lands a hair under 1/60 s.
        _dustNextFrameSeconds = elapsed + 1.0 / MaxFrameRate - 0.0015;
        AlignDustWindow();
        ComposeDustFrame(elapsed);
        _dustBitmap.WritePixels(
            new Int32Rect(0, 0, _dustBitmap.PixelWidth, _dustBitmap.PixelHeight),
            _dustFrame,
            _dustBitmap.PixelWidth * 4,
            0);
    }

    private void ComposeDustFrame(double elapsed)
    {
        if (_dustFrame is null
            || _dustBitmap is null
            || _dustSnapshot is null
            || _dustParticles is null)
        {
            return;
        }

        var buffer = _dustFrame;
        var snapshot = _dustSnapshot;
        var particles = _dustParticles;
        var width = _dustBitmap.PixelWidth;
        var height = _dustBitmap.PixelHeight;
        var snapshotWidth = _dustSnapshotWidth;
        var dpr = _dustDpr;
        Array.Clear(buffer, 0, buffer.Length);
        if (_dustFollowMotion)
        {
            UpdateDustMotionShift();
        }

        foreach (var particle in particles)
        {
            var t = elapsed - particle.Delay;
            double scale = 1;
            double opacity = 1;
            double dx = 0;
            double dy = 0;
            if (t >= 0)
            {
                var life = t / particle.Life;
                if (life >= 1)
                {
                    continue;
                }

                var t2 = t * t;
                dx = (particle.VelocityX * t + particle.AccelerationX * t2) * dpr;
                dy = (particle.VelocityY * t + particle.AccelerationY * t2
                    + Math.Sin(5 * t + particle.Phase) * 7 * t) * dpr;
                scale = 1 - 0.65 * life;
                opacity = 1 - Math.Pow(life, 1.6);
            }

            if (_dustFollowMotion
                && _dustShiftX is not null
                && _dustShiftY is not null
                && particle.GlyphIndex >= 0
                && particle.GlyphIndex < _dustShiftX.Length)
            {
                dx += _dustShiftX[particle.GlyphIndex] * dpr;
                dy += _dustShiftY[particle.GlyphIndex] * dpr;
            }

            var targetWidth = Math.Max(1, (int)Math.Round(particle.SourceWidth * scale));
            var targetHeight = Math.Max(1, (int)Math.Round(particle.SourceHeight * scale));
            var left = (int)Math.Round(
                particle.X + (particle.SourceWidth - targetWidth) / 2.0 + dx);
            var top = (int)Math.Round(
                particle.Y + (particle.SourceHeight - targetHeight) / 2.0 + dy);
            var x0 = Math.Max(0, left);
            var x1 = Math.Min(width, left + targetWidth);
            var y0 = Math.Max(0, top);
            var y1 = Math.Min(height, top + targetHeight);
            if (x0 >= x1 || y0 >= y1)
            {
                continue;
            }

            var factor = (int)(opacity * 255);
            if (factor <= 0)
            {
                continue;
            }

            for (var y = y0; y < y1; y++)
            {
                var sourceY = particle.SourceY + Math.Min(
                    particle.SourceHeight - 1,
                    (int)((y - top + 0.5) * particle.SourceHeight / targetHeight));
                var row = sourceY * snapshotWidth;
                var destinationRow = y * width;
                for (var x = x0; x < x1; x++)
                {
                    var sourceX = particle.SourceX + Math.Min(
                        particle.SourceWidth - 1,
                        (int)((x - left + 0.5) * particle.SourceWidth / targetWidth));
                    var source = (row + sourceX) * 4;
                    var alpha = snapshot[source + 3] * factor / 255;
                    if (alpha <= 0)
                    {
                        continue;
                    }

                    var destination = (destinationRow + x) * 4;
                    var inverse = 255 - alpha;
                    buffer[destination] = (byte)(
                        snapshot[source] * factor / 255 + buffer[destination] * inverse / 255);
                    buffer[destination + 1] = (byte)(
                        snapshot[source + 1] * factor / 255 + buffer[destination + 1] * inverse / 255);
                    buffer[destination + 2] = (byte)(
                        snapshot[source + 2] * factor / 255 + buffer[destination + 2] * inverse / 255);
                    buffer[destination + 3] = (byte)(
                        alpha + buffer[destination + 3] * inverse / 255);
                }
            }
        }
    }

    /// <summary>
    /// Distributes particles across the line's glyphs by their horizontal
    /// position, so per-character float/shake can be applied to each block.
    /// The mapping is proportional over the snapshot's ink range, which is
    /// accurate enough for the few-pixel ambient motion.
    /// </summary>
    private void AssignParticleGlyphs(
        List<DustParticle> particles,
        int inkMinX,
        int inkMaxX,
        int glyphCount)
    {
        var cuts = new double[glyphCount];
        var total = 0.0;
        for (var i = 0; i < glyphCount; i++)
        {
            total += Math.Max(0.001, _unitHosts[i].Width);
            cuts[i] = total;
        }

        var span = inkMaxX - inkMinX;
        foreach (var particle in particles)
        {
            var fraction = Math.Clamp(
                (particle.SourceX + particle.SourceWidth / 2.0 - inkMinX) / span,
                0,
                1);
            var index = 0;
            while (index < glyphCount - 1 && fraction * total > cuts[index])
            {
                index++;
            }

            particle.GlyphIndex = index;
        }
    }

    private void UpdateDustMotionShift()
    {
        if (_dustShiftX is null || _dustShiftY is null)
        {
            return;
        }

        // The live transforms run in texture-scale (plane) units; particles are
        // composited in window DIPs.
        var inverseScale = 1 / _textureScale;
        if (_dustMotionMode == MotionMode.WholeLine)
        {
            var dx = ((_floatTranslate?.X ?? 0) - _dustBaseFloatX) * inverseScale;
            var dy = ((_floatTranslate?.Y ?? 0) - _dustBaseFloatY) * inverseScale;
            Array.Fill(_dustShiftX, dx);
            Array.Fill(_dustShiftY, dy);
            return;
        }

        var count = Math.Min(_dustShiftX.Length, _shakeTransforms.Count);
        for (var i = 0; i < count; i++)
        {
            _dustShiftX[i] = (_shakeTransforms[i].X - (_dustBaseGlyphX?[i] ?? 0)) * inverseScale;
            _dustShiftY[i] = (_shakeTransforms[i].Y - (_dustBaseGlyphY?[i] ?? 0)) * inverseScale;
        }
    }

    /// <summary>
    /// Copies the plane's live layout into a detached visual tree and renders
    /// that instead of the hosted visual, which would otherwise invalidate the
    /// live 3D viewport.
    /// </summary>
    private bool TryCreatePlaneSnapshot(
        double dpr,
        out byte[] pixels,
        out int width,
        out int height)
    {
        pixels = null!;
        width = 0;
        height = 0;
        var plane = _plane;
        if (plane is null)
        {
            return false;
        }

        var planeWidth = plane.ActualWidth > 0 ? plane.ActualWidth : plane.Width;
        var planeHeight = plane.ActualHeight > 0 ? plane.ActualHeight : plane.Height;
        if (planeWidth < 1 || planeHeight < 1)
        {
            return false;
        }

        width = (int)Math.Ceiling(planeWidth * dpr);
        height = (int)Math.Ceiling(planeHeight * dpr);
        if (width < 2 || height < 2)
        {
            return false;
        }

        try
        {
            var snapshotPlane = new Canvas
            {
                Width = planeWidth,
                Height = planeHeight,
                Background = PlaneBoundsBrush,
                ClipToBounds = false,
                IsHitTestVisible = false,
            };

            var snapshotLayer = new Canvas
            {
                Width = _motionLayer.Width,
                Height = _motionLayer.Height,
                Opacity = _motionLayer.Opacity,
                RenderTransformOrigin = _motionLayer.RenderTransformOrigin,
                RenderTransform = CloneTransform(_motionLayer.RenderTransform),
                IsHitTestVisible = false,
            };
            Canvas.SetLeft(snapshotLayer, Canvas.GetLeft(_motionLayer));
            Canvas.SetTop(snapshotLayer, Canvas.GetTop(_motionLayer));
            snapshotPlane.Children.Add(snapshotLayer);

            for (var i = 0; i < _unitHosts.Count && i < _unitImages.Count; i++)
            {
                var host = _unitHosts[i];
                var image = _unitImages[i];
                var snapshotHost = new Canvas
                {
                    Width = host.Width,
                    Height = host.Height,
                    Opacity = host.Opacity,
                    RenderTransform = CloneTransform(host.RenderTransform),
                    IsHitTestVisible = false,
                };
                Canvas.SetLeft(snapshotHost, Canvas.GetLeft(host));
                Canvas.SetTop(snapshotHost, Canvas.GetTop(host));

                var snapshotImage = new Image
                {
                    Source = image.Source,
                    Width = image.Width,
                    Height = image.Height,
                    Stretch = image.Stretch,
                    Opacity = image.Opacity,
                    RenderTransformOrigin = image.RenderTransformOrigin,
                    RenderTransform = CloneTransform(image.RenderTransform),
                    IsHitTestVisible = false,
                };
                Canvas.SetLeft(snapshotImage, Canvas.GetLeft(image));
                Canvas.SetTop(snapshotImage, Canvas.GetTop(image));
                snapshotHost.Children.Add(snapshotImage);
                snapshotLayer.Children.Add(snapshotHost);
            }

            if (_translationImage is not null)
            {
                var translation = _translationImage;
                var snapshotTranslation = new Image
                {
                    Source = translation.Source,
                    Width = translation.Width,
                    Height = translation.Height,
                    Stretch = translation.Stretch,
                    Opacity = translation.Opacity,
                    IsHitTestVisible = false,
                };
                Canvas.SetLeft(snapshotTranslation, Canvas.GetLeft(translation));
                Canvas.SetTop(snapshotTranslation, Canvas.GetTop(translation));
                snapshotLayer.Children.Add(snapshotTranslation);
            }

            snapshotPlane.Measure(new Size(planeWidth, planeHeight));
            snapshotPlane.Arrange(new Rect(0, 0, planeWidth, planeHeight));
            snapshotPlane.UpdateLayout();

            var bitmap = new RenderTargetBitmap(
                width,
                height,
                96 * dpr,
                96 * dpr,
                PixelFormats.Pbgra32);
            bitmap.Render(snapshotPlane);
            pixels = new byte[width * height * 4];
            bitmap.CopyPixels(pixels, width * 4, 0);
            return true;
        }
        catch
        {
            return false;
        }
    }

    private static Transform? CloneTransform(Transform? source)
    {
        switch (source)
        {
            case null:
                return null;
            case TransformGroup group:
                var clone = new TransformGroup();
                foreach (var child in group.Children)
                {
                    var cloned = CloneTransform(child);
                    if (cloned is not null)
                    {
                        clone.Children.Add(cloned);
                    }
                }

                return clone;
            case TranslateTransform translate:
                return new TranslateTransform(translate.X, translate.Y);
            case RotateTransform rotate:
                return new RotateTransform(rotate.Angle, rotate.CenterX, rotate.CenterY);
            case ScaleTransform scale:
                return new ScaleTransform(scale.ScaleX, scale.ScaleY, scale.CenterX, scale.CenterY);
            case MatrixTransform matrix:
                return new MatrixTransform(matrix.Matrix);
            case SkewTransform skew:
                return new SkewTransform(skew.AngleX, skew.AngleY, skew.CenterX, skew.CenterY);
            default:
                return (Transform)source.Clone();
        }
    }

    /// <summary>
    /// Rebuilds the projected line into a window-sized snapshot from a fast 2D
    /// rasterization of a detached copy of the plane. The live visual is never
    /// rendered, so the 3D viewport keeps its texture and cannot flash blank.
    /// </summary>
    private bool TryRenderProjectedDust(
        FrameworkElement root,
        double dpr,
        int snapshotWidth,
        int snapshotHeight,
        out byte[] snapshot)
    {
        snapshot = null!;
        if (!TryCreatePlaneSnapshot(dpr, out var planePixels, out var planeWidth, out var planeHeight))
        {
            return false;
        }

        var origin = TranslatePoint(new Point(0, 0), root);
        var result = new byte[snapshotWidth * snapshotHeight * 4];

        var rect = _dustContentPlane;
        ProjectPlanePoint(rect.Left, rect.Top, origin.X, origin.Y, out var cornerX, out var cornerY);
        var minX = cornerX;
        var maxX = cornerX;
        var minY = cornerY;
        var maxY = cornerY;
        ProjectPlanePoint(rect.Right, rect.Top, origin.X, origin.Y, out cornerX, out cornerY);
        minX = Math.Min(minX, cornerX);
        maxX = Math.Max(maxX, cornerX);
        minY = Math.Min(minY, cornerY);
        maxY = Math.Max(maxY, cornerY);
        ProjectPlanePoint(rect.Right, rect.Bottom, origin.X, origin.Y, out cornerX, out cornerY);
        minX = Math.Min(minX, cornerX);
        maxX = Math.Max(maxX, cornerX);
        minY = Math.Min(minY, cornerY);
        maxY = Math.Max(maxY, cornerY);
        ProjectPlanePoint(rect.Left, rect.Bottom, origin.X, origin.Y, out cornerX, out cornerY);
        minX = Math.Min(minX, cornerX);
        maxX = Math.Max(maxX, cornerX);
        minY = Math.Min(minY, cornerY);
        maxY = Math.Max(maxY, cornerY);

        var x0 = Math.Max(0, (int)Math.Floor(minX * dpr));
        var x1 = Math.Min(snapshotWidth, (int)Math.Ceiling(maxX * dpr));
        var y0 = Math.Max(0, (int)Math.Floor(minY * dpr));
        var y1 = Math.Min(snapshotHeight, (int)Math.Ceiling(maxY * dpr));
        if (x1 <= x0 || y1 <= y0)
        {
            return false;
        }

        Parallel.For(y0, y1, y =>
        {
            var windowY = (y + 0.5) / dpr;
            for (var x = x0; x < x1; x++)
            {
                var windowX = (x + 0.5) / dpr;
                if (!TryUnprojectPlanePoint(
                        windowX,
                        windowY,
                        origin.X,
                        origin.Y,
                        out var planeX,
                        out var planeY))
                {
                    continue;
                }

                var sourceX = planeX * dpr - 0.5;
                var sourceY = planeY * dpr - 0.5;
                var ix = (int)Math.Floor(sourceX);
                var iy = (int)Math.Floor(sourceY);
                if (ix < -1 || iy < -1 || ix >= planeWidth || iy >= planeHeight)
                {
                    continue;
                }

                var fractionX = sourceX - ix;
                var fractionY = sourceY - iy;
                double blue = 0;
                double green = 0;
                double red = 0;
                double alpha = 0;
                for (var sampleY = 0; sampleY <= 1; sampleY++)
                {
                    var row = Math.Clamp(iy + sampleY, 0, planeHeight - 1) * planeWidth;
                    var weightY = sampleY == 0 ? 1 - fractionY : fractionY;
                    for (var sampleX = 0; sampleX <= 1; sampleX++)
                    {
                        var column = Math.Clamp(ix + sampleX, 0, planeWidth - 1);
                        var weight = (sampleX == 0 ? 1 - fractionX : fractionX) * weightY;
                        var index = (row + column) * 4;
                        blue += planePixels[index] * weight;
                        green += planePixels[index + 1] * weight;
                        red += planePixels[index + 2] * weight;
                        alpha += planePixels[index + 3] * weight;
                    }
                }

                var destination = (y * snapshotWidth + x) * 4;
                result[destination] = (byte)blue;
                result[destination + 1] = (byte)green;
                result[destination + 2] = (byte)red;
                result[destination + 3] = (byte)alpha;
            }
        });

        snapshot = result;
        return true;
    }

    private void ProjectPlanePoint(
        double planeX,
        double planeY,
        double originX,
        double originY,
        out double windowX,
        out double windowY)
    {
        var matrix = _dustProjection;
        // The stored matrix already includes the plane-margin translation.
        var x = planeX;
        var y = planeY;
        var w = x * matrix.M14 + y * matrix.M24 + matrix.M44;
        if (Math.Abs(w) < 1e-9)
        {
            w = 1e-9;
        }

        var u = (x * matrix.M11 + y * matrix.M21 + matrix.OffsetX) / w;
        var v = (x * matrix.M12 + y * matrix.M22 + matrix.OffsetY) / w;
        windowX = originX + _dustViewportLeft + (u - _dustPlaneProjectedLeft);
        windowY = originY + _dustViewportTop + (v - _dustPlaneProjectedTop);
    }

    private bool TryUnprojectPlanePoint(
        double windowX,
        double windowY,
        double originX,
        double originY,
        out double planeX,
        out double planeY)
    {
        var matrix = _dustProjection;
        var u = windowX - originX - _dustViewportLeft + _dustPlaneProjectedLeft;
        var v = windowY - originY - _dustViewportTop + _dustPlaneProjectedTop;
        var a11 = matrix.M11 - u * matrix.M14;
        var a12 = matrix.M21 - u * matrix.M24;
        var b1 = u * matrix.M44 - matrix.OffsetX;
        var a21 = matrix.M12 - v * matrix.M14;
        var a22 = matrix.M22 - v * matrix.M24;
        var b2 = v * matrix.M44 - matrix.OffsetY;
        var determinant = a11 * a22 - a12 * a21;
        if (Math.Abs(determinant) < 1e-12)
        {
            planeX = 0;
            planeY = 0;
            return false;
        }

        planeX = (b1 * a22 - a12 * b2) / determinant;
        planeY = (a11 * b2 - b1 * a21) / determinant;
        return true;
    }

    private int FadeDustFallback()
    {
        AppLog.Info("Dust exit fell back to a 350 ms fade.");
        BeginAnimation(
            OpacityProperty,
            new DoubleAnimation(0, TimeSpan.FromMilliseconds(350))
            {
                EasingFunction = new QuadraticEase { EasingMode = EasingMode.EaseOut },
            });
        return 350;
    }

    private static Window CreateDustWindow(
        double dpr,
        int overlayWidth,
        int overlayHeight,
        out Image image)
    {
        var dust = new Window
        {
            WindowStyle = WindowStyle.None,
            ResizeMode = ResizeMode.NoResize,
            AllowsTransparency = true,
            Background = System.Windows.Media.Brushes.Transparent,
            Topmost = true,
            ShowInTaskbar = false,
            ShowActivated = false,
            WindowStartupLocation = WindowStartupLocation.Manual,
            Width = overlayWidth / dpr,
            Height = overlayHeight / dpr,
        };

        image = new Image
        {
            Width = overlayWidth / dpr,
            Height = overlayHeight / dpr,
            Stretch = Stretch.Fill,
            IsHitTestVisible = false,
        };
        dust.Content = image;
        dust.SourceInitialized += (_, _) =>
        {
            var handle = new WindowInteropHelper(dust).Handle;
            var style = GetWindowLong(handle, -20);
            SetWindowLong(handle, -20, style | 0x08000000 | 0x00000080 | 0x00000020);
        };

        return dust;
    }

    /// <summary>
    /// Keeps the particle layer glued to the source element's live viewport
    /// position, so the dust keeps following the line if the host window moves
    /// while the exit is playing.
    /// </summary>
    private void AlignDustWindow()
    {
        if (_dustWindow is null || _dustHostWindow is null)
        {
            return;
        }

        _dustWindow.Left = _dustHostWindow.Left - DustMarginDip;
        _dustWindow.Top = _dustHostWindow.Top - DustMarginDip;
    }

    private void StopDust()
    {
        if (_dustRendering is not null)
        {
            CompositionTarget.Rendering -= _dustRendering;
            _dustRendering = null;
        }

        _dustClock = null;
        _dustBitmap = null;
        _dustFrame = null;
        _dustSnapshot = null;
        _dustParticles = null;
        _dustHostWindow = null;
        _dustFollowMotion = false;
        _dustBaseGlyphX = null;
        _dustBaseGlyphY = null;
        _dustShiftX = null;
        _dustShiftY = null;
        _dustImage = null;
        _dustPreparedWidth = 0;
        _dustPreparedHeight = 0;
        var window = _dustWindow;
        _dustWindow = null;
        if (window is not null)
        {
            window.Content = null;
            window.Close();
        }
    }

    private static bool HasVisiblePixels(
        byte[] pixels,
        int width,
        int x,
        int y,
        int blockWidth,
        int blockHeight)
    {
        for (var row = 0; row < blockHeight; row++)
        {
            var offset = ((y + row) * width + x) * 4;
            for (var column = 0; column < blockWidth; column++)
            {
                if (pixels[offset + column * 4 + 3] > 4)
                {
                    return true;
                }
            }
        }

        return false;
    }

    [DllImport("user32.dll")]
    private static extern int GetWindowLong(IntPtr hWnd, int nIndex);

    [DllImport("user32.dll")]
    private static extern int SetWindowLong(IntPtr hWnd, int nIndex, int dwNewLong);

    private sealed class DustParticle
    {
        public int SourceX { get; init; }

        public int SourceY { get; init; }

        public int SourceWidth { get; init; }

        public int SourceHeight { get; init; }

        public double X { get; set; }

        public double Y { get; set; }

        public double VelocityX { get; init; }

        public double VelocityY { get; init; }

        public double AccelerationX { get; init; }

        public double AccelerationY { get; init; }

        public double Phase { get; init; }

        public double Delay { get; init; }

        public double Life { get; init; }

        /// <summary>Glyph whose live float/shake the block follows.</summary>
        public int GlyphIndex { get; set; }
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

        _floatAmplitude = Math.Clamp(_animation.FloatAmplitude, 0, 16) * _textureScale;
        _shakeAmplitude = Math.Clamp(_animation.ShakeAmplitude, 0, 8) * _textureScale;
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
