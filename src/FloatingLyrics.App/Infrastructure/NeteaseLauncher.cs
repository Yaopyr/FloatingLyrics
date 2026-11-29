using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using System.Security;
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
        foreach (var process in Process.GetProcessesByName(ProcessName))
        {
            using (process)
            {
                // The client's MainWindowHandle often points at the mini player
                // or is zero when the main window was closed to the tray. Prefer
                // the hidden OrpheusBrowserHost window, then fall back to the
                // process's reported main window.
                var handle = FindMainWindow(process.Id);
                if (handle == IntPtr.Zero)
                {
                    handle = process.MainWindowHandle;
                }

                if (handle == IntPtr.Zero)
                {
                    continue;
                }

                if (NativeMethods.IsIconic(handle))
                {
                    NativeMethods.ShowWindow(handle, SwRestore);
                }
                else
                {
                    NativeMethods.ShowWindow(handle, SwShow);
                }

                NativeMethods.SetForegroundWindow(handle);
                return true;
            }
        }

        return false;
    }

    private static IntPtr FindMainWindow(int processId)
    {
        var main = IntPtr.Zero;
        var fallback = IntPtr.Zero;
        NativeMethods.EnumWindows(
            (hwnd, _) =>
            {
                NativeMethods.GetWindowThreadProcessId(hwnd, out var owner);
                if (owner != processId)
                {
                    return true;
                }

                var className = ReadClassName(hwnd);
                if (string.Equals(className, MainWindowClass, StringComparison.Ordinal))
                {
                    main = hwnd;
                    return false;
                }

                if (fallback == IntPtr.Zero
                    && NativeMethods.IsWindowVisible(hwnd)
                    && !string.Equals(className, "MiniPlayer", StringComparison.Ordinal)
                    && !string.Equals(className, "DesktopLyrics", StringComparison.Ordinal)
                    && !string.Equals(className, "IME", StringComparison.Ordinal))
                {
                    fallback = hwnd;
                }

                return true;
            },
            IntPtr.Zero);

        return main != IntPtr.Zero ? main : fallback;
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
        [DllImport("user32.dll")]
        [return: MarshalAs(UnmanagedType.Bool)]
        internal static extern bool EnumWindows(EnumWindowsProc lpEnumFunc, IntPtr lParam);

        [DllImport("user32.dll")]
        [return: MarshalAs(UnmanagedType.Bool)]
        internal static extern bool IsWindowVisible(IntPtr hWnd);

        [DllImport("user32.dll")]
        [return: MarshalAs(UnmanagedType.Bool)]
        internal static extern bool IsIconic(IntPtr hWnd);

        [DllImport("user32.dll", CharSet = CharSet.Unicode)]
        internal static extern int GetClassName(IntPtr hWnd, System.Text.StringBuilder className, int maxCount);

        [DllImport("user32.dll")]
        internal static extern uint GetWindowThreadProcessId(IntPtr hWnd, out int lpdwProcessId);

        [DllImport("user32.dll")]
        [return: MarshalAs(UnmanagedType.Bool)]
        internal static extern bool ShowWindow(IntPtr hWnd, int nCmdShow);

        [DllImport("user32.dll")]
        [return: MarshalAs(UnmanagedType.Bool)]
        internal static extern bool SetForegroundWindow(IntPtr hWnd);
    }
}
