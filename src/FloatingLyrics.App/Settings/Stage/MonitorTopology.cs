using System.Windows;
using FloatingLyrics.App.Overlay;

namespace FloatingLyrics.App.Settings.Stage;

/// <summary>One monitor rectangle on the topology canvas.</summary>
internal sealed record MonitorBox(string Id, Rect Bounds, bool IsPrimary);

/// <summary>
/// Pure geometry and enabled-monitor selection for the topology: no WPF beyond
/// <see cref="Rect"/>, no state. The desktop bounds keep their real
/// proportions, the whole topology is centred inside the canvas and the
/// configured padding is left free on every side, so two monitors never overlap
/// regardless of their arrangement.
/// </summary>
internal static class MonitorTopology
{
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
