using System.Runtime.InteropServices;
using System.Windows.Interop;
using System.Windows.Threading;
using FloatingLyrics.Core.Placement;
using Microsoft.Win32;

namespace FloatingLyrics.App.Overlay;

public sealed record MonitorInfo(
    string Id,
    PixelRect Bounds,
    PixelRect WorkArea,
    double DpiScale,
    bool IsPrimary);

/// <summary>
/// Enumerates physical display monitors and raises <see cref="Changed"/> when
/// the display topology or the per-monitor DPI changes. All rectangles are in
/// physical pixels so callers can place windows with <c>SetWindowPos</c>.
/// </summary>
public sealed class MonitorService : IDisposable
{
    private const int WmDisplayChange = 0x007E;
    private const int WmDpiChanged = 0x02E0;
    private const int WmSettingChange = 0x001A;
    private const uint MonitorInfoPrimary = 0x00000001;

    private readonly HwndSource _source;
    private readonly Dispatcher _dispatcher = Dispatcher.CurrentDispatcher;
    private readonly DispatcherTimer _refreshTimer;
    private IReadOnlyList<MonitorInfo> _monitors;
    private bool _disposed;

    public MonitorService()
    {
        _source = new HwndSource(new HwndSourceParameters("FloatingLyrics.MonitorService")
        {
            WindowStyle = 0,
            ExtendedWindowStyle = 0,
            Width = 0,
            Height = 0,
        });
        _source.AddHook(WndProc);

        // WM_DPICHANGED is only delivered to windows on the affected monitor,
        // and the hidden helper window stays on the primary monitor, so also
        // react to the broadcast settings/display notifications and coalesce
        // the resulting burst.
        _refreshTimer = new DispatcherTimer(DispatcherPriority.Background)
        {
            Interval = TimeSpan.FromMilliseconds(300),
        };
        _refreshTimer.Tick += OnRefreshTimerTick;
        SystemEvents.DisplaySettingsChanged += OnDisplaySettingsChanged;

        _monitors = Enumerate();
    }

    public event Action? Changed;

    public IReadOnlyList<MonitorInfo> GetMonitors() =>
        _disposed ? Array.Empty<MonitorInfo>() : _monitors;

    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        _refreshTimer.Stop();
        _refreshTimer.Tick -= OnRefreshTimerTick;
        SystemEvents.DisplaySettingsChanged -= OnDisplaySettingsChanged;
        _source.RemoveHook(WndProc);
        _source.Dispose();
        _monitors = Array.Empty<MonitorInfo>();
    }

    private IntPtr WndProc(IntPtr hwnd, int msg, IntPtr wParam, IntPtr lParam, ref bool handled)
    {
        if (msg is WmDisplayChange or WmDpiChanged or WmSettingChange)
        {
            ScheduleRefresh();
        }

        return IntPtr.Zero;
    }

    private void ScheduleRefresh()
    {
        if (_disposed)
        {
            return;
        }

        _refreshTimer.Stop();
        _refreshTimer.Start();
    }

    private void OnRefreshTimerTick(object? sender, EventArgs e)
    {
        _refreshTimer.Stop();
        if (_disposed)
        {
            return;
        }

        _monitors = Enumerate();
        Changed?.Invoke();
    }

    private void OnDisplaySettingsChanged(object? sender, EventArgs e)
    {
        if (_disposed || _dispatcher.HasShutdownStarted || _dispatcher.HasShutdownFinished)
        {
            return;
        }

        if (_dispatcher.CheckAccess())
        {
            ScheduleRefresh();
        }
        else
        {
            _dispatcher.BeginInvoke(DispatcherPriority.Background, new Action(ScheduleRefresh));
        }
    }

    private static IReadOnlyList<MonitorInfo> Enumerate()
    {
        var monitors = new List<MonitorInfo>();
        NativeMethods.EnumDisplayMonitors(
            IntPtr.Zero,
            IntPtr.Zero,
            (IntPtr monitor, IntPtr hdc, ref RECT rect, IntPtr data) =>
            {
                var info = new MONITORINFOEX
                {
                    cbSize = Marshal.SizeOf<MONITORINFOEX>(),
                    szDevice = string.Empty,
                };
                if (NativeMethods.GetMonitorInfo(monitor, ref info))
                {
                    monitors.Add(new MonitorInfo(
                        info.szDevice,
                        ToPixelRect(info.rcMonitor),
                        ToPixelRect(info.rcWork),
                        GetDpiScale(monitor),
                        (info.dwFlags & MonitorInfoPrimary) != 0));
                }

                return true;
            },
            IntPtr.Zero);

        return monitors;
    }

    private static double GetDpiScale(IntPtr monitor)
    {
        var result = NativeMethods.GetDpiForMonitor(
            monitor,
            MonitorDpiType.Effective,
            out var dpiX,
            out _);
        return result == 0 && dpiX > 0 ? dpiX / 96.0 : 1.0;
    }

    private static PixelRect ToPixelRect(RECT rect) => new(
        rect.Left,
        rect.Top,
        Math.Max(0, rect.Right - rect.Left),
        Math.Max(0, rect.Bottom - rect.Top));

    private enum MonitorDpiType
    {
        Effective = 0,
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct RECT
    {
        public int Left;
        public int Top;
        public int Right;
        public int Bottom;
    }

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct MONITORINFOEX
    {
        public int cbSize;
        public RECT rcMonitor;
        public RECT rcWork;
        public uint dwFlags;

        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 32)]
        public string szDevice;
    }

    private delegate bool MonitorEnumProc(
        IntPtr hMonitor,
        IntPtr hdcMonitor,
        ref RECT lprcMonitor,
        IntPtr dwData);

    private static class NativeMethods
    {
        [DllImport("user32.dll")]
        [return: MarshalAs(UnmanagedType.Bool)]
        internal static extern bool EnumDisplayMonitors(
            IntPtr hdc,
            IntPtr lprcClip,
            MonitorEnumProc lpfnEnum,
            IntPtr dwData);

        [DllImport("user32.dll", CharSet = CharSet.Unicode)]
        [return: MarshalAs(UnmanagedType.Bool)]
        internal static extern bool GetMonitorInfo(IntPtr hMonitor, ref MONITORINFOEX lpmi);

        [DllImport("Shcore.dll")]
        internal static extern int GetDpiForMonitor(
            IntPtr hmonitor,
            MonitorDpiType dpiType,
            out uint dpiX,
            out uint dpiY);
    }
}
