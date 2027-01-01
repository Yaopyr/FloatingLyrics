using System.Runtime.InteropServices;

namespace FloatingLyrics.App.Overlay;

/// <summary>
/// Reads the global cursor position in physical pixels. The overlay surfaces
/// are click-through, so the position is polled with the same Win32 call the
/// taskbar widget already uses; no global mouse hook is registered. The process
/// is PerMonitorV2 DPI aware, so the coordinates are already physical; the
/// caller converts them with the monitor DPI of the line being moved. A failed
/// read is reported as <c>null</c> so the caller can simply skip the frame.
/// </summary>
internal static class CursorSampler
{
    public static (int X, int Y)? TryGetCursor()
    {
        try
        {
            return NativeMethods.GetCursorPos(out var point) ? (point.X, point.Y) : null;
        }
        catch (Exception ex) when (ex is DllNotFoundException or EntryPointNotFoundException)
        {
            return null;
        }
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct NativePoint
    {
        public int X;
        public int Y;
    }

    private static class NativeMethods
    {
        [DllImport("user32.dll", SetLastError = true)]
        [return: MarshalAs(UnmanagedType.Bool)]
        internal static extern bool GetCursorPos(out NativePoint point);
    }
}
