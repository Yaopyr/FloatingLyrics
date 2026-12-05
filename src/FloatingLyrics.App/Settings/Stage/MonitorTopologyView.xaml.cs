using System.Windows;
using System.Windows.Input;
using FloatingLyrics.App.Overlay;
using FloatingLyrics.App.Overlay.Rendering;
using FloatingLyrics.Core.Config;
using FloatingLyrics.Core.Placement;
using UserControl = System.Windows.Controls.UserControl;

namespace FloatingLyrics.App.Settings.Stage;

/// <summary>One monitor box rendered on the topology canvas.</summary>
internal sealed record MonitorTopologyItem(
    string Id,
    Rect Bounds,
    bool IsPrimary,
    bool IsEnabled,
    string Label,
    string Tooltip,
    Rect Hint)
{
    public Visibility HintVisibility =>
        IsEnabled && Hint.Width > 0 && Hint.Height > 0 ? Visibility.Visible : Visibility.Collapsed;
}

/// <summary>
/// Draws the real monitor arrangement as clickable boxes. Clicking a monitor
/// toggles it in <c>Layout.Monitors</c> (an empty list means every monitor), and
/// every enabled monitor shows a placement hint rectangle computed with the
/// same <see cref="PlacementEngine"/> the overlay uses. The view only recomputes
/// on load, on a canvas resize, on a configuration change and on a monitor
/// topology change; it never renders per frame.
/// </summary>
public partial class MonitorTopologyView : UserControl, IDisposable
{
    private const double CanvasPadding = 8;

    // Fixed seed so a refresh does not move the hint rectangles; the hint is a
    // static illustration, not an animation.
    private const int HintSeed = 0x5EED;

    // One row of the configured font size is a representative line height.
    private const double RepresentativeLineHeightScale = 1.4;

    private MonitorService? _monitors;
    private SettingsSession? _session;
    private bool _disposed;

    public MonitorTopologyView()
    {
        InitializeComponent();
        Loaded += OnLoaded;
        CanvasHost.SizeChanged += OnCanvasSizeChanged;
    }

    /// <summary>
    /// Binds the view to the live monitor service and the settings session.
    /// Safe to call once; the window calls it after <c>InitializeComponent</c>.
    /// </summary>
    internal void Initialize(MonitorService monitors, SettingsSession session)
    {
        ArgumentNullException.ThrowIfNull(monitors);
        ArgumentNullException.ThrowIfNull(session);

        _monitors = monitors;
        _session = session;
        _monitors.Changed += OnMonitorsChanged;
        _session.Changed += OnSessionChanged;
        Refresh();
    }

    /// <summary>Recomputes the boxes and their placement hints from current state.</summary>
    internal void Refresh()
    {
        if (_disposed || _monitors is null || _session is null)
        {
            return;
        }

        var width = CanvasHost.ActualWidth;
        var height = CanvasHost.ActualHeight;
        if (!(width > 0) || !(height > 0))
        {
            // Not laid out yet; Loaded/SizeChanged will call back.
            return;
        }

        var monitors = _monitors.GetMonitors();
        var boxes = MonitorTopology.Layout(monitors, width, height, CanvasPadding);
        if (boxes.Count == 0)
        {
            MonitorBoxes.ItemsSource = null;
            EmptyHint.Visibility = monitors.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
            return;
        }

        EmptyHint.Visibility = Visibility.Collapsed;

        var config = _session.Current;
        var enabledIds = new HashSet<string>(
            MonitorTopology.EnabledMonitors(monitors, config.Layout.Monitors)
                .Select(monitor => monitor.Id),
            StringComparer.OrdinalIgnoreCase);

        var items = new List<MonitorTopologyItem>(boxes.Count);
        for (var i = 0; i < boxes.Count; i++)
        {
            var box = boxes[i];
            var monitor = monitors[i];
            var isEnabled = enabledIds.Contains(box.Id);
            items.Add(new MonitorTopologyItem(
                box.Id,
                box.Bounds,
                box.IsPrimary,
                isEnabled,
                LabelFor(monitor),
                TooltipFor(monitor),
                isEnabled ? HintFor(monitor, box.Bounds, config) : default));
        }

        MonitorBoxes.ItemsSource = items;
    }

    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        Loaded -= OnLoaded;
        CanvasHost.SizeChanged -= OnCanvasSizeChanged;

        if (_monitors is not null)
        {
            _monitors.Changed -= OnMonitorsChanged;
            _monitors = null;
        }

        if (_session is not null)
        {
            _session.Changed -= OnSessionChanged;
            _session = null;
        }
    }

    private void OnLoaded(object sender, RoutedEventArgs e) => Refresh();

    private void OnCanvasSizeChanged(object sender, SizeChangedEventArgs e) => Refresh();

    private void OnMonitorsChanged() => Refresh();

    private void OnSessionChanged(AppConfig config) => Refresh();

    private void OnMonitorClick(object sender, MouseButtonEventArgs e)
    {
        if (_disposed || _monitors is null || _session is null)
        {
            return;
        }

        if (e.OriginalSource is not FrameworkElement element
            || element.DataContext is not MonitorTopologyItem item)
        {
            return;
        }

        var monitors = _monitors.GetMonitors();
        var next = MonitorTopology.Toggle(monitors, _session.Current.Layout.Monitors, item.Id);
        _session.Update(config => config.Layout.Monitors = [.. next]);
        e.Handled = true;
    }

    private static string LabelFor(MonitorInfo monitor)
    {
        var size = $"{monitor.Bounds.Width:0}×{monitor.Bounds.Height:0}";
        return monitor.IsPrimary ? $"主屏 · {size}" : $"副屏 · {size}";
    }

    private static string TooltipFor(MonitorInfo monitor) =>
        $"{monitor.Id}\n{monitor.Bounds.Width:0}×{monitor.Bounds.Height:0} · 点击启用/停用";

    /// <summary>
    /// Placement hint for one enabled monitor, in canvas coordinates. The
    /// representative line uses the configured maximum width and one row at the
    /// configured font size; the padded surface goes through
    /// <see cref="PlacementEngine"/> exactly like the overlay, and the drawn
    /// rectangle is the visible content inside that surface.
    /// </summary>
    private static Rect HintFor(MonitorInfo monitor, Rect box, AppConfig config)
    {
        var bounds = monitor.Bounds;
        if (!(bounds.Width > 0) || !(bounds.Height > 0))
        {
            return default;
        }

        var scale = box.Width / bounds.Width;
        if (!(scale > 0))
        {
            return default;
        }

        var dpiScale = monitor.DpiScale > 0 ? monitor.DpiScale : 1.0;
        var workArea = monitor.WorkArea;

        var contentWidth = Math.Max(1, workArea.Width * Math.Clamp(config.Layout.MaxWidthRatio, 0, 1));
        var contentHeight = Math.Max(
            1,
            config.Appearance.FontSize * RepresentativeLineHeightScale * dpiScale);
        var padding = LinePreparation.WindowPadding * dpiScale;
        var margin = Math.Max(0, config.Layout.Margin) * dpiScale;
        var gap = Math.Max(0, config.Layout.Gap) * dpiScale;

        var anchor = PlacementEngine.Place(
            contentWidth + padding * 2,
            contentHeight + padding * 2,
            new[] { workArea },
            Array.Empty<PixelRect>(),
            new PlacementOptions(margin, gap),
            new Random(HintSeed));

        var x = box.X + (anchor.X + padding - bounds.X) * scale;
        var y = box.Y + (anchor.Y + padding - bounds.Y) * scale;
        return new Rect(x, y, contentWidth * scale, contentHeight * scale);
    }
}
