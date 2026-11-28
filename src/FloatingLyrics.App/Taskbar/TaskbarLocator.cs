using System.Runtime.InteropServices;
using FloatingLyrics.Core.Placement;

namespace FloatingLyrics.App.Taskbar;

/// <summary>
/// Geometry of the primary taskbar needed to place the now-playing widget.
/// </summary>
public readonly record struct TaskbarSnapshot(
    PixelRect Taskbar,
    PixelRect TrayNotify,
    PixelRect Screen,
    double DpiScale);

/// <summary>
/// Finds the shell taskbar and its notification area and reports their physical
/// rectangles plus the monitor rectangle and the taskbar DPI. Every lookup runs
/// fresh so an explorer restart is picked up on the next poll; any missing piece
/// yields <c>false</c> and the caller keeps the widget hidden.
/// </summary>
public static class TaskbarLocator
{
    private const uint MonitorDefaultToNearest = 0x00000002;

    public static bool TryGet(out TaskbarSnapshot snapshot)
    {
        snapshot = default;

        var taskbar = NativeMethods.FindWindow("Shell_TrayWnd", null);
        if (taskbar == IntPtr.Zero)
        {
            return false;
        }

        var tray = NativeMethods.FindWindowEx(taskbar, IntPtr.Zero, "TrayNotifyWnd", null);
        if (tray == IntPtr.Zero)
        {
            return false;
        }

        if (!NativeMethods.GetWindowRect(taskbar, out var taskbarRect)
            || !NativeMethods.GetWindowRect(tray, out var trayRect))
        {
            return false;
        }

        var monitor = NativeMethods.MonitorFromWindow(taskbar, MonitorDefaultToNearest);
        if (monitor == IntPtr.Zero)
        {
            return false;
        }

        var monitorInfo = new MONITORINFO { cbSize = Marshal.SizeOf<MONITORINFO>() };
        if (!NativeMethods.GetMonitorInfo(monitor, ref monitorInfo))
        {
            return false;
        }

        var dpi = NativeMethods.GetDpiForWindow(taskbar);
        var dpiScale = dpi > 0 ? dpi / 96.0 : 1.0;

        snapshot = new TaskbarSnapshot(
            ToPixelRect(taskbarRect),
            ToPixelRect(trayRect),
            ToPixelRect(monitorInfo.rcMonitor),
            dpiScale);
        return true;
    }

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
        [DllImport("user32.dll", CharSet = CharSet.Unicode)]
        internal static extern IntPtr FindWindow(string? className, string? windowName);

        [DllImport("user32.dll", CharSet = CharSet.Unicode)]
        internal static extern IntPtr FindWindowEx(
            IntPtr parent,
            IntPtr childAfter,
            string? className,
            string? windowName);

        [DllImport("user32.dll")]
        [return: MarshalAs(UnmanagedType.Bool)]
        internal static extern bool GetWindowRect(IntPtr hWnd, out RECT rect);

        [DllImport("user32.dll")]
        internal static extern IntPtr MonitorFromWindow(IntPtr hwnd, uint flags);

        [DllImport("user32.dll", EntryPoint = "GetMonitorInfoW")]
        [return: MarshalAs(UnmanagedType.Bool)]
        internal static extern bool GetMonitorInfo(IntPtr monitor, ref MONITORINFO info);

        [DllImport("user32.dll")]
        internal static extern uint GetDpiForWindow(IntPtr hwnd);
    }
}
