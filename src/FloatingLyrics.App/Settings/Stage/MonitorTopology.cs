using System.Windows;
using FloatingLyrics.App.Overlay;
using FloatingLyrics.App.Overlay.Rendering;
using FloatingLyrics.Core.Config;
using FloatingLyrics.Core.Placement;

namespace FloatingLyrics.App.Settings.Stage;

/// <summary>One monitor rectangle on the topology canvas.</summary>
internal sealed record MonitorBox(string Id, Rect Bounds, bool IsPrimary);

/// <summary>
/// Pure geometry for the monitor topology: no WPF beyond <see cref="Rect"/>, no
/// state. The desktop bounds keep their real proportions, the whole topology is
/// centred inside the canvas and the configured padding is left free on every
/// side, so two monitors never overlap regardless of their arrangement.
/// </summary>
internal static class MonitorTopology
{
    // Fixed seed so a refresh does not move the hint rectangles; the hint is a
    // static illustration, not an animation.
    private const int HintSeed = 0x5EED;

    // One row of the configured font size is a representative line height.
    private const double RepresentativeLineHeightScale = 1.4;

    /// <summary>
    /// Scales and centres every monitor inside the canvas. Returns one box per
    /// input monitor, in input order.
    /// </summary>
    public static IReadOnlyList<MonitorBox> Layout(
        IReadOnlyList<MonitorInfo> monitors,
        double canvasWidth,
        double canvasHeight,
        double padding)
    {
        ArgumentNullException.ThrowIfNull(monitors);

        if (monitors.Count == 0)
        {
            return Array.Empty<MonitorBox>();
        }

        var left = monitors.Min(monitor => monitor.Bounds.X);
        var top = monitors.Min(monitor => monitor.Bounds.Y);
        var right = monitors.Max(monitor => monitor.Bounds.Right);
        var bottom = monitors.Max(monitor => monitor.Bounds.Bottom);
        var unionWidth = right - left;
        var unionHeight = bottom - top;
        if (!(unionWidth > 0) || !(unionHeight > 0))
        {
            return Array.Empty<MonitorBox>();
        }

        var availableWidth = Math.Max(0, canvasWidth - padding * 2);
        var availableHeight = Math.Max(0, canvasHeight - padding * 2);
        var scale = Math.Min(availableWidth / unionWidth, availableHeight / unionHeight);
        if (double.IsNaN(scale) || double.IsInfinity(scale) || scale < 0)
        {
            scale = 0;
        }

        // Centre the scaled union: the free space is split evenly on both sides,
        // and the union origin is shifted so negative monitor coordinates work.
        var offsetX = padding + (availableWidth - unionWidth * scale) / 2 - left * scale;
        var offsetY = padding + (availableHeight - unionHeight * scale) / 2 - top * scale;

        var boxes = new MonitorBox[monitors.Count];
        for (var i = 0; i < monitors.Count; i++)
        {
            var monitor = monitors[i];
            var bounds = monitor.Bounds;
            boxes[i] = new MonitorBox(
                monitor.Id,
                new Rect(
                    offsetX + bounds.X * scale,
                    offsetY + bounds.Y * scale,
                    Math.Max(0, bounds.Width) * scale,
                    Math.Max(0, bounds.Height) * scale),
                monitor.IsPrimary);
        }

        return boxes;
    }

    /// <summary>
    /// Maps a physical placement anchor into monitor-local canvas coordinates.
    /// The view positions every monitor box itself, so the hint must be relative
    /// to the box; adding the box origin again would shift it twice.
    /// </summary>
    public static Rect HintInMonitor(
        PixelRect anchor,
        PixelRect monitorBounds,
        double scale,
        double padding,
        double contentWidth,
        double contentHeight) =>
        new(
            (anchor.X + padding - monitorBounds.X) * scale,
            (anchor.Y + padding - monitorBounds.Y) * scale,
            contentWidth * scale,
            contentHeight * scale);

    /// <summary>
    /// Clamps a monitor-local hint fully inside its monitor box, leaving
    /// <paramref name="inset"/> free on every side so a dashed stroke is not
    /// clipped at the border. The size is clamped first, then the position.
    /// </summary>
    public static Rect InsetHint(Rect hint, double boxWidth, double boxHeight, double inset)
    {
        if (hint.Width <= 0 || hint.Height <= 0 || boxWidth <= 0 || boxHeight <= 0)
        {
            return hint;
        }

        var width = Math.Min(hint.Width, Math.Max(0, boxWidth - inset * 2));
        var height = Math.Min(hint.Height, Math.Max(0, boxHeight - inset * 2));
        var maxX = Math.Max(inset, boxWidth - inset - width);
        var maxY = Math.Max(inset, boxHeight - inset - height);

        return new Rect(
            Math.Clamp(hint.X, inset, maxX),
            Math.Clamp(hint.Y, inset, maxY),
            width,
            height);
    }

    /// <summary>
    /// Placement hint for one enabled monitor, in monitor-local canvas
    /// coordinates. The representative line uses the configured maximum width
    /// and one row at the configured font size; the padded surface goes through
    /// <see cref="PlacementEngine"/> exactly like the overlay, and the drawn
    /// rectangle is the visible content inside that surface.
    /// </summary>
    public static Rect HintFor(MonitorInfo monitor, Rect box, AppConfig config)
    {
        ArgumentNullException.ThrowIfNull(monitor);
        ArgumentNullException.ThrowIfNull(config);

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

        // Same limit as LinePreparation.Plan: the configured ratio caps the
        // visible content, and the padded surface still has to fit the monitor.
        var maxWidth = workArea.Width * Math.Clamp(config.Layout.MaxWidthRatio, 0, 1);
        var contentWidth = Math.Max(
            1,
            LineFit.ContentLimit(maxWidth, workArea.Width, LinePreparation.PaddingPixels(dpiScale)));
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

        return HintInMonitor(anchor, bounds, scale, padding, contentWidth, contentHeight);
    }

    /// <summary>
    /// Enabled monitors for the topology. An empty configured list means every
    /// monitor is enabled; stale ids that match no attached monitor also fall
    /// back to every monitor, matching the overlay's own selection rule.
    /// </summary>
    public static IReadOnlyList<MonitorInfo> EnabledMonitors(
        IReadOnlyList<MonitorInfo> monitors,
        IReadOnlyList<string> configured)
    {
        ArgumentNullException.ThrowIfNull(monitors);
        ArgumentNullException.ThrowIfNull(configured);

        if (monitors.Count == 0 || configured.Count == 0)
        {
            return monitors;
        }

        var selected = monitors
            .Where(monitor => configured.Contains(monitor.Id, StringComparer.OrdinalIgnoreCase))
            .ToList();

        return selected.Count > 0 ? selected : monitors;
    }

    /// <summary>
    /// Configured list after toggling <paramref name="id"/>. All-enabled is
    /// stored as the empty list, so enabling the last missing monitor clears the
    /// list instead of listing every id.
    /// </summary>
    public static IReadOnlyList<string> Toggle(
        IReadOnlyList<MonitorInfo> monitors,
        IReadOnlyList<string> configured,
        string id)
    {
        ArgumentNullException.ThrowIfNull(monitors);
        ArgumentNullException.ThrowIfNull(configured);
        ArgumentNullException.ThrowIfNull(id);

        var enabled = EnabledMonitors(monitors, configured);
        var next = enabled
            .Where(monitor => !string.Equals(monitor.Id, id, StringComparison.OrdinalIgnoreCase))
            .Select(monitor => monitor.Id)
            .ToList();

        if (next.Count == enabled.Count)
        {
            // The monitor was disabled: enable it again with its own casing.
            var monitor = monitors.FirstOrDefault(
                candidate => string.Equals(candidate.Id, id, StringComparison.OrdinalIgnoreCase));
            if (monitor is not null)
            {
                next.Add(monitor.Id);
            }
        }

        if (next.Count >= monitors.Count)
        {
            next.Clear();
        }

        return next;
    }
}
