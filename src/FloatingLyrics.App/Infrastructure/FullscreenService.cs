using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Text;
using System.Windows.Threading;
using FloatingLyrics.Core.Placement;
using FloatingLyrics.Core.Windows;

namespace FloatingLyrics.App.Infrastructure;

/// <summary>
/// Polls the foreground window once per second and reports when a real
/// fullscreen window (not maximized, not the shell, not our own overlay) covers
/// its monitor.
/// </summary>
public sealed class FullscreenService : IDisposable
{
    private const uint MonitorDefaultToNearest = 0x00000002;
    private const int DwmwaCloaked = 14;

    // Shell surfaces (Start, search, quick settings, notification center, task
    // switcher, tray flyouts) can cover the monitor like a fullscreen game. They
    // must not hide the taskbar widget: the user is still on the desktop.
    private static readonly HashSet<string> ShellUiProcesses = new(StringComparer.OrdinalIgnoreCase)
    {
        "explorer",
        "ShellExperienceHost",
        "StartMenuExperienceHost",
        "SearchHost",
        "TextInputHost",
        "ShellHost",
        "LockApp",
    };

    private static readonly HashSet<string> ShellOverlayClasses = new(StringComparer.Ordinal)
    {
        "Progman",
        "WorkerW",
        "Shell_TrayWnd",
        "MultitaskingViewFrame",
        "XamlExplorerHostIslandWindow",
        "TaskSwitcherWnd",
        "ForegroundStaging",
    };

    private readonly DispatcherTimer _timer;
    private readonly int _ownProcessId = Environment.ProcessId;
    private bool _isFullscreen;
    private bool _disposed;

    public FullscreenService()
    {
        _timer = new DispatcherTimer(DispatcherPriority.Background)
        {
            Interval = TimeSpan.FromSeconds(1),
        };
        _timer.Tick += OnTick;
    }

    public event Action<bool>? FullscreenChanged;

    /// <summary>Last detected fullscreen state, refreshed once per poll.</summary>
    public bool IsFullscreen => _isFullscreen;

    public void Start()
    {
        if (_disposed)
        {
            return;
        }

        Poll();
        _timer.Start();
    }

    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        _timer.Stop();
        _timer.Tick -= OnTick;
    }

    private void OnTick(object? sender, EventArgs e) => Poll();

    private void Poll()
    {
        var foreground = NativeMethods.GetForegroundWindow();
        if (foreground == IntPtr.Zero || !NativeMethods.GetWindowRect(foreground, out var rect))
        {
            SetState(false);
            return;
        }

        var monitor = NativeMethods.MonitorFromWindow(foreground, MonitorDefaultToNearest);
        var monitorInfo = new MONITORINFO { cbSize = Marshal.SizeOf<MONITORINFO>() };
        if (monitor == IntPtr.Zero || !NativeMethods.GetMonitorInfo(monitor, ref monitorInfo))
        {
            SetState(false);
            return;
        }

        NativeMethods.GetWindowThreadProcessId(foreground, out var processId);
        var className = GetClassName(foreground);
        var processName = GetProcessName(processId);
        var shell = ShellOverlayClasses.Contains(className)
            || ShellUiProcesses.Contains(processName);
        var info = new WindowInfo(
            ToPixelRect(rect),
            NativeMethods.IsZoomed(foreground),
            shell,
            IsCloaked(foreground),
            processId == _ownProcessId);

        SetState(FullscreenDetector.IsFullscreen(info, ToPixelRect(monitorInfo.rcMonitor)));
    }

    private static string GetProcessName(int processId)
    {
        try
        {
            using var process = Process.GetProcessById(processId);
            return process.ProcessName;
        }
        catch (Exception ex) when (ex is ArgumentException or InvalidOperationException)
        {
            return string.Empty;
        }
    }

    private void SetState(bool isFullscreen)
    {
        if (_disposed || isFullscreen == _isFullscreen)
        {
            return;
        }

        _isFullscreen = isFullscreen;
        FullscreenChanged?.Invoke(isFullscreen);
    }

    private static string GetClassName(IntPtr hwnd)
    {
        var buffer = new StringBuilder(256);
        NativeMethods.GetClassName(hwnd, buffer, buffer.Capacity);
        return buffer.ToString();
    }

    private static bool IsCloaked(IntPtr hwnd) =>
        NativeMethods.DwmGetWindowAttribute(hwnd, DwmwaCloaked, out var cloaked, sizeof(int)) == 0
        && cloaked != 0;

    private static PixelRect ToPixelRect(RECT rect) => new(
        rect.Left,
        rect.Top,
        Math.Max(0, rect.Right - rect.Left),
        Math.Max(0, rect.Bottom - rect.Top));

    [StructLayout(LayoutKind.Sequential)]
    private struct RECT
    {
        public int Left;
        public int Top;
        public int Right;
        public int Bottom;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct MONITORINFO
    {
        public int cbSize;
        public RECT rcMonitor;
        public RECT rcWork;
        public uint dwFlags;
    }

    private static class NativeMethods
    {
        [DllImport("user32.dll")]
        internal static extern IntPtr GetForegroundWindow();

        [DllImport("user32.dll")]
        [return: MarshalAs(UnmanagedType.Bool)]
        internal static extern bool GetWindowRect(IntPtr hWnd, out RECT lpRect);

        [DllImport("user32.dll")]
        [return: MarshalAs(UnmanagedType.Bool)]
        internal static extern bool IsZoomed(IntPtr hWnd);

        [DllImport("user32.dll", CharSet = CharSet.Unicode)]
        internal static extern int GetClassName(IntPtr hWnd, StringBuilder lpClassName, int nMaxCount);

        [DllImport("user32.dll")]
        internal static extern uint GetWindowThreadProcessId(IntPtr hWnd, out int lpdwProcessId);

        [DllImport("user32.dll")]
        internal static extern IntPtr MonitorFromWindow(IntPtr hwnd, uint dwFlags);

        [DllImport("user32.dll")]
        [return: MarshalAs(UnmanagedType.Bool)]
        internal static extern bool GetMonitorInfo(IntPtr hMonitor, ref MONITORINFO lpmi);

        [DllImport("dwmapi.dll")]
        internal static extern int DwmGetWindowAttribute(
            IntPtr hwnd,
            int dwAttribute,
            out int pvAttribute,
            int cbAttribute);
    }
}
