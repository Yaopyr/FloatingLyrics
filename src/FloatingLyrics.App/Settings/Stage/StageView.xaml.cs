using System.Diagnostics;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Shapes;
using System.Windows.Threading;
using FloatingLyrics.App.Cover;
using FloatingLyrics.Core.Config;
using Brush = System.Windows.Media.Brush;
using Color = System.Windows.Media.Color;
using Pen = System.Windows.Media.Pen;
using Point = System.Windows.Point;
using Rectangle = System.Windows.Shapes.Rectangle;
using UserControl = System.Windows.Controls.UserControl;

namespace FloatingLyrics.App.Settings.Stage;

/// <summary>
/// Hosts the in-window stage: a <see cref="WriteableBitmap"/> that the
/// <see cref="StageRenderer"/> fills through its back buffer, plus vector guide
/// lines (work-area border, margin box, max-width band and gap marker) drawn on
/// top. A 32 ms timer renders at most 30 fps; frames with no animation cost
/// nothing because the renderer skips them. The control stops itself when it is
/// not visible or the host window is minimised.
/// </summary>
public partial class StageView : UserControl, IDisposable
{
    private static readonly TimeSpan FrameInterval = TimeSpan.FromMilliseconds(32);

    // A slider drag raises Changed on every tick. A leading-edge throttle shows
    // the first tick immediately, then allows at most one rebuild per 100 ms
    // (with a trailing rebuild so the final value always lands). This keeps the
    // canvas tracking the drag live at ~10 rebuilds/second instead of 60 while
    // leaving the desktop overlay's 16 ms frame clock room on the UI thread.
    private static readonly TimeSpan RefreshCoalesceInterval = TimeSpan.FromMilliseconds(100);

    private readonly DispatcherTimer _timer;
    private readonly DispatcherTimer _refreshTimer;
    private readonly Stopwatch _clock = new();
    private readonly Stopwatch _rebuildClock = new();

    private AppConfig _config = AppConfig.CreateDefault();
    private StageRenderer? _renderer;
    private ICoverPaletteSource? _coverPaletteSource;
    private WriteableBitmap? _bitmap;
    private Window? _hostWindow;
    private int _pixelWidth;
    private int _pixelHeight;
    private int _rebuildCount;
    private int _rendererGeneration;
    private double _dpiScale = 1.0;
    private TimeSpan _lastNow;
    private bool _refreshPending;
    private bool _hasRebuilt;
    private bool _running;
    private bool _disposed;

    public StageView()
    {
        InitializeComponent();

        _timer = new DispatcherTimer(DispatcherPriority.Render, Dispatcher.CurrentDispatcher)
        {
            Interval = FrameInterval,
        };
        _timer.Tick += OnTimerTick;

        _refreshTimer = new DispatcherTimer(DispatcherPriority.Background, Dispatcher.CurrentDispatcher)
        {
            Interval = RefreshCoalesceInterval,
        };
        _refreshTimer.Tick += OnRefreshTimerTick;

        Loaded += OnLoaded;
        Unloaded += OnUnloaded;
        IsVisibleChanged += OnIsVisibleChanged;
        SizeChanged += OnSizeChanged;
    }

    /// <summary>Number of configuration-driven rebuilds, exposed for the test.</summary>
    internal int RebuildCount => _rebuildCount;

    /// <summary>How many times the bitmap/renderer pair was recreated.</summary>
    internal int RendererGeneration => _rendererGeneration;

    /// <summary>True while a renderer and its bitmap are alive.</summary>
    internal bool HasRenderer => _renderer is not null;

    /// <summary>Device-pixel width the stage currently renders into.</summary>
    internal int StagePixelWidth => _pixelWidth;

    /// <summary>Device-pixel height the stage currently renders into.</summary>
    internal int StagePixelHeight => _pixelHeight;

    /// <summary>
    /// Configuration the stage renders. The host sets it from
    /// <c>SettingsSession.Current</c> and calls <see cref="Refresh"/> from the
    /// session's <c>Changed</c> event.
    /// </summary>
    public AppConfig Config
    {
        get => _config;
        set
        {
            _config = value ?? AppConfig.CreateDefault();
            if (IsLoaded && !_disposed)
            {
                Refresh();
            }
        }
    }

    /// <summary>
    /// 封面调色板 source for the stage. While the stage is live, a palette
    /// change rebuilds it through the same throttled <see cref="Refresh"/> path
    /// configuration changes use, keeping the played position.
    /// </summary>
    internal ICoverPaletteSource? CoverPaletteSource
    {
        get => _coverPaletteSource;
        set
        {
            if (_disposed || ReferenceEquals(_coverPaletteSource, value))
            {
                return;
            }

            if (_coverPaletteSource is not null)
            {
                _coverPaletteSource.Changed -= OnCoverPaletteSourceChanged;
            }

            _coverPaletteSource = value;

            if (_coverPaletteSource is not null)
            {
                _coverPaletteSource.Changed += OnCoverPaletteSourceChanged;
            }

            if (_renderer is not null)
            {
                // The renderer captures the source when it is created; recreate
                // the pair so the next frames read the new source.
                ReleaseRenderer();
                EnsureRenderer();
                Refresh();
            }
        }
    }

    /// <summary>Starts the 32 ms frame timer. Safe to call repeatedly.</summary>
    public void Start()
    {
        if (_disposed || !IsLoaded)
        {
            return;
        }

        EnsureRenderer();
        if (_renderer is null)
        {
            return;
        }

        if (!_running)
        {
            _renderer.Rebuild(_config);
            _clock.Restart();
            _lastNow = TimeSpan.Zero;
            _running = true;
            RenderOnce();
        }

        _timer.Start();
    }

    /// <summary>Stops the frame timer; the next <see cref="Start"/> restarts the loop.</summary>
    public void Stop()
    {
        _running = false;
        _timer.Stop();
    }

    /// <summary>
    /// Rebuilds the stage from <see cref="Config"/> with a leading-edge throttle.
    /// The first change after ~100 ms of quiet rebuilds immediately so a slider
    /// tick is visible at once; changes that arrive inside the window schedule
    /// exactly one trailing rebuild at <c>lastRebuild + 100 ms</c> so the final
    /// value is always rendered. The rebuild keeps the current sample, popped
    /// units and line start time, so dragging a style slider does not restart the
    /// animation.
    /// </summary>
    public void Refresh()
    {
        if (_disposed)
        {
            return;
        }

        _refreshPending = true;
        if (!_hasRebuilt || _rebuildClock.Elapsed >= RefreshCoalesceInterval)
        {
            ApplyPendingRefresh();
            return;
        }

        // Inside the window: keep the already scheduled trailing edge instead of
        // pushing it out on every tick, so a continuous drag rebuilds ~10 times a
        // second rather than waiting for the drag to stop.
        if (_refreshTimer.IsEnabled)
        {
            return;
        }

        var remaining = RefreshCoalesceInterval - _rebuildClock.Elapsed;
        _refreshTimer.Interval = remaining > TimeSpan.Zero ? remaining : TimeSpan.Zero;
        _refreshTimer.Start();
    }

    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        Stop();

        _timer.Tick -= OnTimerTick;
        _refreshTimer.Stop();
        _refreshTimer.Tick -= OnRefreshTimerTick;
        Loaded -= OnLoaded;
        Unloaded -= OnUnloaded;
        IsVisibleChanged -= OnIsVisibleChanged;
        SizeChanged -= OnSizeChanged;

        if (_coverPaletteSource is not null)
        {
            _coverPaletteSource.Changed -= OnCoverPaletteSourceChanged;
            _coverPaletteSource = null;
        }

        if (_hostWindow is not null)
        {
            _hostWindow.StateChanged -= OnHostStateChanged;
            _hostWindow = null;
        }

        ReleaseRenderer();
    }

    private void OnLoaded(object sender, RoutedEventArgs e)
    {
        _hostWindow = Window.GetWindow(this);
        if (_hostWindow is not null)
        {
            _hostWindow.StateChanged -= OnHostStateChanged;
            _hostWindow.StateChanged += OnHostStateChanged;
        }

        UpdateStageLayout();
        UpdateRunning();
    }

    private void OnUnloaded(object sender, RoutedEventArgs e)
    {
        Stop();
        _refreshTimer.Stop();
        _refreshPending = false;

        if (_hostWindow is not null)
        {
            _hostWindow.StateChanged -= OnHostStateChanged;
            _hostWindow = null;
        }

        ReleaseRenderer();
    }

    private void OnIsVisibleChanged(object sender, DependencyPropertyChangedEventArgs e) => UpdateRunning();

    /// <summary>
    /// A new 封面调色板 (track change) rebuilds the live stage without
    /// restarting the animation. Only a live renderer listens: before the stage
    /// is laid out, or after unload/dispose dropped the renderer, the next
    /// rebuild reads the source anyway.
    /// </summary>
    private void OnCoverPaletteSourceChanged()
    {
        if (!_disposed && _renderer is not null)
        {
            Refresh();
        }
    }

    private void OnSizeChanged(object sender, SizeChangedEventArgs e) => UpdateStageLayout();

    private void OnHostStateChanged(object? sender, EventArgs e) => UpdateRunning();

    private void OnTimerTick(object? sender, EventArgs e)
    {
        if (!_running || _disposed)
        {
            return;
        }

        if (!IsStageVisible())
        {
            UpdateRunning();
            return;
        }

        RenderOnce();
    }

    private void OnRefreshTimerTick(object? sender, EventArgs e)
    {
        _refreshTimer.Stop();
        ApplyPendingRefresh();
    }

    private void ApplyPendingRefresh()
    {
        _refreshTimer.Stop();
        if (!_refreshPending || _disposed)
        {
            _refreshPending = false;
            return;
        }

        _refreshPending = false;
        EnsureRenderer();
        if (_renderer is null)
        {
            return;
        }

        _renderer.Rebuild(_config, preservePlayback: true);
        _rebuildCount++;
        _hasRebuilt = true;
        _rebuildClock.Restart();
        DrawGuides();

        if (_running)
        {
            RenderOnce();
        }
    }

    private void UpdateRunning()
    {
        if (_disposed || !IsLoaded)
        {
            Stop();
            return;
        }

        if (IsStageVisible())
        {
            Start();
        }
        else
        {
            Stop();
        }
    }

    private bool IsStageVisible() =>
        IsVisible
        && (Window.GetWindow(this)?.WindowState ?? WindowState.Normal) != WindowState.Minimized;

    private void UpdateStageLayout()
    {
        var availableWidth = ActualWidth;
        var availableHeight = ActualHeight;
        if (!(availableWidth > 0) || !(availableHeight > 0))
        {
            return;
        }

        var scale = Math.Min(
            availableWidth / StageRenderer.VirtualWidth,
            availableHeight / StageRenderer.VirtualHeight);
        if (!(scale > 0))
        {
            return;
        }

        StageLayer.Width = StageRenderer.VirtualWidth * scale;
        StageLayer.Height = StageRenderer.VirtualHeight * scale;

        var dpi = VisualTreeHelper.GetDpi(this).DpiScaleX;
        _dpiScale = dpi > 0 ? dpi : 1.0;

        var pixelWidth = Math.Max(1, (int)Math.Round(StageLayer.Width * _dpiScale));
        var pixelHeight = Math.Max(1, (int)Math.Round(StageLayer.Height * _dpiScale));
        if (pixelWidth != _pixelWidth || pixelHeight != _pixelHeight)
        {
            _pixelWidth = pixelWidth;
            _pixelHeight = pixelHeight;
            ReleaseRenderer();
            EnsureRenderer();

            if (_running)
            {
                _renderer?.Rebuild(_config);
            }
        }

        DrawGuides();
    }

    private void EnsureRenderer()
    {
        if (_renderer is not null || _pixelWidth <= 0 || _pixelHeight <= 0)
        {
            return;
        }

        _bitmap = new WriteableBitmap(
            _pixelWidth,
            _pixelHeight,
            96 * _dpiScale,
            96 * _dpiScale,
            PixelFormats.Pbgra32,
            null);
        StageImage.Source = _bitmap;
        _renderer = new StageRenderer(
            _pixelWidth,
            _pixelHeight,
            stageCursor: ReadStageCursor,
            coverPaletteSource: _coverPaletteSource);
        _rendererGeneration++;
    }

    /// <summary>
    /// Maps a point in <see cref="StageLayer"/> DIPs to the renderer's virtual
    /// 1280x720 stage DIPs. The layer is that virtual stage scaled to fit its
    /// slot (same 16:9 ratio), so each axis scales by its own layer extent.
    /// Only points inside the layer — the visible stage area — map to a stage
    /// coordinate; anything outside (the settings window around the stage, or
    /// outside the window entirely) returns null so it never triggers the
    /// parallax, even when it happens to sit near a lyric line in stage DIPs.
    /// Also returns null before the layer has a size.
    /// </summary>
    internal static Point? ToVirtualStagePoint(Point layerPoint, double layerWidth, double layerHeight)
    {
        if (!(layerWidth > 0) || !(layerHeight > 0))
        {
            return null;
        }

        if (!(layerPoint.X >= 0) || !(layerPoint.X <= layerWidth)
            || !(layerPoint.Y >= 0) || !(layerPoint.Y <= layerHeight))
        {
            return null;
        }

        return new Point(
            layerPoint.X * StageRenderer.VirtualWidth / layerWidth,
            layerPoint.Y * StageRenderer.VirtualHeight / layerHeight);
    }

    /// <summary>
    /// Reads the real cursor for the stage parallax. <see cref="Mouse.GetPosition(UIElement)"/>
    /// returns DIPs relative to <see cref="StageLayer"/> (WPF resolves the
    /// screen position with the per-monitor DPI and the layer's placement).
    /// A cursor outside the visible stage layer yields null, which the renderer
    /// treats as "no mouse influence" and returns the lines to their base pose;
    /// a cursor inside the layer is still checked against each line's circular
    /// recognition range (diameter = lyric width). The renderer only calls this while
    /// the switch is on; the check here keeps a disabled stage from touching the
    /// mouse at all.
    /// </summary>
    private Point? ReadStageCursor()
    {
        if (_disposed || !_config.Animation.PerspectiveParallax)
        {
            return null;
        }

        try
        {
            return ToVirtualStagePoint(Mouse.GetPosition(StageLayer), StageLayer.ActualWidth, StageLayer.ActualHeight);
        }
        catch (InvalidOperationException)
        {
            // No presentation source yet (e.g. while tearing down): skip frame.
            return null;
        }
    }

    private void ReleaseRenderer()
    {
        _renderer?.Dispose();
        _renderer = null;
        StageImage.Source = null;
        _bitmap = null;
    }

    private unsafe void RenderOnce()
    {
        if (_disposed || _renderer is null || _bitmap is null)
        {
            return;
        }

        var now = _clock.Elapsed;
        var delta = (now - _lastNow).TotalSeconds;
        _lastNow = now;
        if (double.IsNaN(delta) || delta < 0)
        {
            delta = 0;
        }

        var stride = _pixelWidth * 4;
        _bitmap.Lock();
        try
        {
            var buffer = new Span<byte>((void*)_bitmap.BackBuffer, stride * _pixelHeight);
            if (_renderer.RenderFrame(now, delta, buffer, stride))
            {
                _bitmap.AddDirtyRect(new Int32Rect(0, 0, _pixelWidth, _pixelHeight));
            }
        }
        finally
        {
            _bitmap.Unlock();
        }
    }

    private void DrawGuides()
    {
        GuideLayer.Children.Clear();

        var scale = StageLayer.Width / StageRenderer.VirtualWidth;
        if (double.IsNaN(scale) || double.IsInfinity(scale) || !(scale > 0))
        {
            return;
        }

        var border = CreatePen(Color.FromArgb(0x45, 0xE8, 0xE8, 0xEC), 1);
        AddRectangle(0, 0, StageRenderer.VirtualWidth, StageRenderer.VirtualHeight, scale, null, border);

        var margin = Math.Clamp(_config.Layout.Margin, 0, 200);
        if (margin > 0)
        {
            var marginPen = CreateDashedPen(Color.FromArgb(0x66, 0x6E, 0x9B, 0xFF), 1);
            AddRectangle(
                margin,
                margin,
                StageRenderer.VirtualWidth - margin * 2,
                StageRenderer.VirtualHeight - margin * 2,
                scale,
                null,
                marginPen);
        }

        var ratio = Math.Clamp(_config.Layout.MaxWidthRatio, 0, 1);
        var band = StageRenderer.VirtualWidth * ratio;
        if (band > 0 && band < StageRenderer.VirtualWidth)
        {
            var bandX = (StageRenderer.VirtualWidth - band) / 2;
            var bandFill = new SolidColorBrush(Color.FromArgb(0x14, 0x6E, 0x9B, 0xFF));
            bandFill.Freeze();
            AddRectangle(bandX, 0, band, StageRenderer.VirtualHeight, scale, bandFill, null);

            var bandPen = CreateDashedPen(Color.FromArgb(0x55, 0x6E, 0x9B, 0xFF), 1);
            AddLine(bandX, 0, bandX, StageRenderer.VirtualHeight, scale, bandPen);
            AddLine(bandX + band, 0, bandX + band, StageRenderer.VirtualHeight, scale, bandPen);
        }

        var gap = Math.Clamp(_config.Layout.Gap, 0, 100);
        if (gap > 0)
        {
            var gapPen = CreatePen(Color.FromArgb(0x88, 0xFF, 0xE4, 0x5C), 1);
            var y = StageRenderer.VirtualHeight - margin - 10;
            var center = StageRenderer.VirtualWidth / 2.0;
            AddLine(center - gap / 2, y, center + gap / 2, y, scale, gapPen);
            AddLine(center - gap / 2, y - 4, center - gap / 2, y + 4, scale, gapPen);
            AddLine(center + gap / 2, y - 4, center + gap / 2, y + 4, scale, gapPen);
        }
    }

    private static Pen CreatePen(Color color, double thickness)
    {
        var brush = new SolidColorBrush(color);
        brush.Freeze();
        var pen = new Pen(brush, thickness);
        pen.Freeze();
        return pen;
    }

    private static Pen CreateDashedPen(Color color, double thickness)
    {
        var brush = new SolidColorBrush(color);
        brush.Freeze();
        var pen = new Pen(brush, thickness)
        {
            DashStyle = new DashStyle([4, 4], 0),
            DashCap = PenLineCap.Flat,
        };
        pen.Freeze();
        return pen;
    }

    private void AddRectangle(
        double x,
        double y,
        double width,
        double height,
        double scale,
        Brush? fill,
        Pen? stroke)
    {
        var rectangle = new Rectangle
        {
            Width = Math.Max(0, width) * scale,
            Height = Math.Max(0, height) * scale,
            Fill = fill,
        };
        if (stroke is not null)
        {
            ApplyStroke(rectangle, stroke);
        }

        Canvas.SetLeft(rectangle, x * scale);
        Canvas.SetTop(rectangle, y * scale);
        GuideLayer.Children.Add(rectangle);
    }

    private void AddLine(
        double x1,
        double y1,
        double x2,
        double y2,
        double scale,
        Pen stroke)
    {
        var line = new Line
        {
            X1 = x1 * scale,
            Y1 = y1 * scale,
            X2 = x2 * scale,
            Y2 = y2 * scale,
        };
        ApplyStroke(line, stroke);
        GuideLayer.Children.Add(line);
    }

    private static void ApplyStroke(Shape shape, Pen pen)
    {
        shape.Stroke = pen.Brush;
        shape.StrokeThickness = pen.Thickness;
        shape.StrokeDashCap = pen.DashCap;
        if (pen.DashStyle.Dashes.Count > 0)
        {
            shape.StrokeDashArray = pen.DashStyle.Dashes;
        }
    }
}
