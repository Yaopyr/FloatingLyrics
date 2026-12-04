using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using System.Security;
using System.Threading;
using FloatingLyrics.Core.Windows;
using Microsoft.Win32;

namespace FloatingLyrics.App.Infrastructure;

/// <summary>
/// Brings the NetEase Cloud Music desktop client to the foreground, or starts it
/// when it is not running. Every step is best effort: failures are logged and
/// reported as <c>false</c>, never thrown.
/// </summary>
public static class NeteaseLauncher
{
    private const string ProcessName = "cloudmusic";
    private const string AppPathKey =
        @"Software\Microsoft\Windows\CurrentVersion\App Paths\cloudmusic.exe";
    private const string MainWindowClass = "OrpheusBrowserHost";
    private const int SwShow = 5;
    private const int SwRestore = 9;
    private const int HwndTopmost = -1;
    private const int HwndNoTopmost = -2;
    private const int SwpNoMove = 0x0002;
    private const int SwpNoSize = 0x0001;
    private const int SwpShowWindow = 0x0040;
    private const int WmSysCommand = 0x0112;
    private const int ScRestore = 0xF120;
    private const int SmtoAbortIfHung = 0x0002;

    /// <summary>
    /// Activates a running client, otherwise starts it from disk, otherwise
    /// falls back to <paramref name="sourceId"/> through the shell.
    /// </summary>
    public static bool TryOpen(string? sourceId = null)
    {
        try
        {
            try
            {
                if (TryActivateRunning())
                {
                    AppLog.Info("NetEase client window restored.");
                    return true;
                }

                AppLog.Info("No running NetEase client window found.");

                // The 3.x client can run without any top-level window while the
                // UI is closed to the tray. Launching the executable again does
                // not surface the UI, but its own protocol handler does open the
                // main window in the running instance. This is attempted even
                // when the process list looks empty, because that check is racy
                // while the client is still starting.
                if (TryActivateViaProtocol())
                {
                    AppLog.Info("NetEase client window restored through the orpheus protocol.");
                    return true;
                }
            }
            catch (Exception ex)
            {
                AppLog.Error("NetEase client could not be activated.", ex);
            }

            if (TryStartFromExecutable())
            {
                return true;
            }

            if (!string.IsNullOrWhiteSpace(sourceId) && TryStartFromAppId(sourceId))
            {
                return true;
            }
        }
        catch (Exception ex)
        {
            AppLog.Error("NetEase client open failed unexpectedly.", ex);
        }

        AppLog.Warn("NetEase client could not be opened.");
        return false;
    }

    private static bool TryActivateRunning()
    {
        // The main window class is unique to the client. A global class search
        // does not depend on process enumeration, which some environments
        // restrict (observed: GetProcessesByName returned 0 while the
        // OrpheusBrowserHost window existed and was minimized to the taskbar).
        var global = NativeMethods.FindWindow(MainWindowClass, null);
        if (global != IntPtr.Zero && TryActivateWindow(global))
        {
            return true;
        }

        var processes = Process.GetProcessesByName(ProcessName);
        try
        {
            // Pass 1: the real client window, even when hidden to the tray.
            foreach (var process in processes)
            {
                var handle = FindWindowByClass(process.Id, MainWindowClass);
                if (handle != IntPtr.Zero && TryActivateWindow(handle))
                {
                    return true;
                }
            }

            // Pass 2: a visible, non-empty fallback window. Helper processes own
            // 0x0 or message-only windows; restoring one looks like nothing
            // happened while hiding the real client from the tray.
            foreach (var process in processes)
            {
                var handle = FindFallbackWindow(process.Id);
                if (handle != IntPtr.Zero && TryActivateWindow(handle))
                {
                    return true;
                }
            }

            return false;
        }
        finally
        {
            foreach (var process in processes)
            {
                process.Dispose();
            }
        }
    }

    /// <summary>
    /// Activates one window and reports whether it is no longer minimized. A
    /// minimized client stays iconic when this process is not allowed to
    /// restore it (for example a restricted token); the caller then falls back
    /// to the orpheus protocol, which lets the client restore itself.
    /// </summary>
    private static bool TryActivateWindow(IntPtr handle)
    {
        BringToForeground(handle);

        // Restoring a minimized window is handled on the client's UI thread
        // and completes asynchronously; give it a moment before deciding.
        for (var attempt = 0; attempt < 5; attempt++)
        {
            if (!NativeMethods.IsIconic(handle))
            {
                return true;
            }

            Thread.Sleep(100);
        }

        return false;
    }

    /// <summary>
    /// Raises an existing window to the foreground. The widget is a layered
    /// <c>WS_EX_NOACTIVATE</c> window, so plain <c>SetForegroundWindow</c> can
    /// be refused; attaching to the foreground input queue first makes the
    /// restore reliable. The topmost pulse is reverted immediately, so the
    /// target window is not left above other applications. A minimized window
    /// is restored with the same <c>SC_RESTORE</c> command its taskbar button
    /// sends, because <c>ShowWindow</c> from another process is only queued and
    /// can be dropped while the client's input queue is busy.
    /// </summary>
    private static void BringToForeground(IntPtr handle)
    {
        var foreground = NativeMethods.GetForegroundWindow();
        var foregroundThread = foreground == IntPtr.Zero
            ? 0
            : NativeMethods.GetWindowThreadProcessId(foreground, out _);
        var currentThread = NativeMethods.GetCurrentThreadId();
        var attached = foregroundThread != 0
            && foregroundThread != currentThread
            && NativeMethods.AttachThreadInput(currentThread, foregroundThread, true);

        try
        {
            if (NativeMethods.IsIconic(handle))
            {
                NativeMethods.SendMessageTimeout(
                    handle,
                    WmSysCommand,
                    new IntPtr(ScRestore),
                    IntPtr.Zero,
                    SmtoAbortIfHung,
                    2000,
                    out _);
            }

            NativeMethods.ShowWindowAsync(handle, NativeMethods.IsIconic(handle) ? SwRestore : SwShow);
            NativeMethods.SetWindowPos(handle, new IntPtr(HwndTopmost), 0, 0, 0, 0, SwpNoMove | SwpNoSize | SwpShowWindow);
            NativeMethods.SetWindowPos(handle, new IntPtr(HwndNoTopmost), 0, 0, 0, 0, SwpNoMove | SwpNoSize | SwpShowWindow);
            NativeMethods.BringWindowToTop(handle);
            NativeMethods.SetForegroundWindow(handle);
        }
        finally
        {
            if (attached)
            {
                NativeMethods.AttachThreadInput(currentThread, foregroundThread, false);
            }
        }
    }

    private static bool TryActivateViaProtocol()
    {
        try
        {
            using var started = Process.Start(new ProcessStartInfo("orpheus://") { UseShellExecute = true });
            AppLog.Info("NetEase orpheus protocol was launched.");
        }
        catch (Exception ex) when (ex is System.ComponentModel.Win32Exception or InvalidOperationException or IOException)
        {
            AppLog.Warn($"NetEase orpheus protocol could not be launched: {ex.Message}");
            return false;
        }

        // The running client creates its main window asynchronously after the
        // protocol call and can take several seconds, so poll for up to 6 s
        // before declaring failure.
        for (var attempt = 0; attempt < 30; attempt++)
        {
            Thread.Sleep(200);
            if (TryActivateRunning())
            {
                return true;
            }
        }

        return false;
    }

    private static IntPtr FindWindowByClass(int processId, string className)
    {
        var found = IntPtr.Zero;
        NativeMethods.EnumWindows(
            (hwnd, _) =>
            {
                NativeMethods.GetWindowThreadProcessId(hwnd, out var owner);
                if (owner != processId
                    || !string.Equals(ReadClassName(hwnd), className, StringComparison.Ordinal))
                {
                    return true;
                }

                found = hwnd;
                return false;
            },
            IntPtr.Zero);

        return found;
    }

    private static IntPtr FindFallbackWindow(int processId)
    {
        var found = IntPtr.Zero;
        NativeMethods.EnumWindows(
            (hwnd, _) =>
            {
                NativeMethods.GetWindowThreadProcessId(hwnd, out var owner);
                if (owner != processId || !NativeMethods.IsWindowVisible(hwnd))
                {
                    return true;
                }

                var className = ReadClassName(hwnd);
                if (string.Equals(className, "MiniPlayer", StringComparison.Ordinal)
                    || string.Equals(className, "DesktopLyrics", StringComparison.Ordinal)
                    || string.Equals(className, "IME", StringComparison.Ordinal)
                    || string.Equals(className, "MSCTFIME UI", StringComparison.Ordinal))
                {
                    return true;
                }

                if (!NativeMethods.GetWindowRect(hwnd, out var rect)
                    || rect.Right - rect.Left <= 0
                    || rect.Bottom - rect.Top <= 0)
                {
                    return true;
                }

                found = hwnd;
                return false;
            },
            IntPtr.Zero);

        return found;
    }

    private static string ReadClassName(IntPtr hwnd)
    {
        var buffer = new System.Text.StringBuilder(256);
        NativeMethods.GetClassName(hwnd, buffer, buffer.Capacity);
        return buffer.ToString();
    }

    private static bool TryStartFromExecutable()
    {
        var path = NeteaseInstall.Locate(ReadRegistryPath(), FallbackPaths(), File.Exists);
        if (path is null)
        {
            AppLog.Warn("NetEase executable was not found in the registry or known folders.");
            return false;
        }

        try
        {
            using var started = Process.Start(new ProcessStartInfo(path) { UseShellExecute = true });
            AppLog.Info($"NetEase client started from {path}.");
            return true;
        }
        catch (Exception ex) when (ex is System.ComponentModel.Win32Exception or InvalidOperationException or IOException)
        {
            AppLog.Error($"NetEase client could not be started from {path}.", ex);
            return false;
        }
    }

    private static bool TryStartFromAppId(string sourceId)
    {
        try
        {
            using var started = Process.Start("explorer.exe", $"shell:AppsFolder\\{sourceId}");
            AppLog.Info($"NetEase client launched through {sourceId}.");
            return true;
        }
        catch (Exception ex) when (ex is System.ComponentModel.Win32Exception or InvalidOperationException or IOException)
        {
            AppLog.Error($"NetEase client could not be launched through {sourceId}.", ex);
            return false;
        }
    }

    private static string? ReadRegistryPath()
    {
        foreach (var root in new[] { Registry.CurrentUser, Registry.LocalMachine })
        {
            try
            {
                using var key = root.OpenSubKey(AppPathKey);
                if (key?.GetValue(null) is string path && !string.IsNullOrWhiteSpace(path))
                {
                    return path.Trim().Trim('"');
                }
            }
            catch (Exception ex) when (ex is SecurityException or UnauthorizedAccessException or IOException)
            {
                AppLog.Warn($"NetEase registry path could not be read: {ex.Message}");
            }
        }

        return null;
    }

    private static IReadOnlyList<string> FallbackPaths() =>
    [
        Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles),
            "NetEase", "CloudMusic", "cloudmusic.exe"),
        Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.ProgramFilesX86),
            "NetEase", "CloudMusic", "cloudmusic.exe"),
        Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
            "NetEase", "CloudMusic", "cloudmusic.exe"),
    ];

    private delegate bool EnumWindowsProc(IntPtr hWnd, IntPtr lParam);

    private static class NativeMethods
    {
        [DllImport("user32.dll", CharSet = CharSet.Unicode)]
        internal static extern IntPtr FindWindow(string? className, string? windowName);

        [DllImport("user32.dll")]
        [return: MarshalAs(UnmanagedType.Bool)]
        internal static extern bool EnumWindows(EnumWindowsProc lpEnumFunc, IntPtr lParam);

        [DllImport("user32.dll")]
        [return: MarshalAs(UnmanagedType.Bool)]
        internal static extern bool IsWindowVisible(IntPtr hWnd);

        [DllImport("user32.dll")]
        [return: MarshalAs(UnmanagedType.Bool)]
        internal static extern bool GetWindowRect(IntPtr hWnd, out Rect lpRect);

        [DllImport("user32.dll")]
        [return: MarshalAs(UnmanagedType.Bool)]
        internal static extern bool IsIconic(IntPtr hWnd);

        [DllImport("user32.dll", CharSet = CharSet.Unicode)]
        internal static extern int GetClassName(IntPtr hWnd, System.Text.StringBuilder className, int maxCount);

        [DllImport("user32.dll")]
        internal static extern uint GetWindowThreadProcessId(IntPtr hWnd, out int lpdwProcessId);

        [DllImport("user32.dll")]
        [return: MarshalAs(UnmanagedType.Bool)]
        internal static extern bool ShowWindowAsync(IntPtr hWnd, int nCmdShow);

        [DllImport("user32.dll", CharSet = CharSet.Unicode)]
        internal static extern IntPtr SendMessageTimeout(
            IntPtr hWnd,
            int msg,
            IntPtr wParam,
            IntPtr lParam,
            int flags,
            int timeout,
            out IntPtr result);

        [DllImport("user32.dll")]
        [return: MarshalAs(UnmanagedType.Bool)]
        internal static extern bool SetForegroundWindow(IntPtr hWnd);

        [DllImport("user32.dll")]
        internal static extern IntPtr GetForegroundWindow();

        [DllImport("kernel32.dll")]
        internal static extern uint GetCurrentThreadId();

        [DllImport("user32.dll")]
        [return: MarshalAs(UnmanagedType.Bool)]
        internal static extern bool AttachThreadInput(uint idAttach, uint idAttachTo, [MarshalAs(UnmanagedType.Bool)] bool fAttach);

        [DllImport("user32.dll")]
        [return: MarshalAs(UnmanagedType.Bool)]
        internal static extern bool BringWindowToTop(IntPtr hWnd);

        [DllImport("user32.dll")]
        [return: MarshalAs(UnmanagedType.Bool)]
        internal static extern bool SetWindowPos(
            IntPtr hWnd,
            IntPtr hWndInsertAfter,
            int x,
            int y,
            int cx,
            int cy,
            uint uFlags);

        [StructLayout(LayoutKind.Sequential)]
        internal struct Rect
        {
            public int Left;
            public int Top;
            public int Right;
            public int Bottom;
        }
    }
}
