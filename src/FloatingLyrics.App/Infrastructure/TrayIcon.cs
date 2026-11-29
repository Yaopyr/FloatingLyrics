using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Windows.Interop;
using System.Windows.Threading;
using FloatingLyrics.App.Engine;
using FloatingLyrics.App.UI;

namespace FloatingLyrics.App.Infrastructure;

/// <summary>
/// Owns the WinForms <see cref="NotifyIcon"/> and shows the shared acrylic
/// menu on right-click. NotifyIcon callbacks are marshalled onto the WPF
/// dispatcher so every overlay/config touch happens on the UI thread.
/// </summary>
public sealed class TrayIcon : IDisposable
{
    private const int TooltipMaxLength = 63;

    private readonly LyricEngine _engine;
    private readonly AppMenu _menu;
    private readonly Action _openSettings;
    private readonly Dispatcher _dispatcher;
    private readonly NotifyIcon _notifyIcon;
    private AcrylicMenuWindow? _menuWindow;
    private string? _updateUrl;
    private bool _disposed;

    public TrayIcon(LyricEngine engine, AppMenu menu, Action openSettings)
    {
        _engine = engine ?? throw new ArgumentNullException(nameof(engine));
        _menu = menu ?? throw new ArgumentNullException(nameof(menu));
        _openSettings = openSettings ?? throw new ArgumentNullException(nameof(openSettings));
        _dispatcher = System.Windows.Application.Current?.Dispatcher ?? Dispatcher.CurrentDispatcher;

        _notifyIcon = new NotifyIcon
        {
            Icon = LoadAppIcon(),
            Text = BuildTooltip(_engine.Status),
            Visible = true,
        };
        _notifyIcon.DoubleClick += OnDoubleClick;
        _notifyIcon.MouseUp += OnMouseUp;
        _notifyIcon.BalloonTipClicked += OnBalloonTipClicked;

        _engine.StatusChanged += OnEngineStatusChanged;
    }

    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        _engine.StatusChanged -= OnEngineStatusChanged;
        _notifyIcon.DoubleClick -= OnDoubleClick;
        _notifyIcon.MouseUp -= OnMouseUp;
        _notifyIcon.BalloonTipClicked -= OnBalloonTipClicked;
        _notifyIcon.Visible = false;
        _notifyIcon.Dispose();

        _menuWindow?.Close();
        _menuWindow = null;
    }

    private static Icon LoadAppIcon()
    {
        try
        {
            var path = Environment.ProcessPath;
            if (!string.IsNullOrWhiteSpace(path))
            {
                var icon = Icon.ExtractAssociatedIcon(path);
                if (icon is not null)
                {
                    return icon;
                }
            }
        }
        catch
        {
            // Fall back to the generic icon if the executable icon is unavailable.
        }

        return SystemIcons.Application;
    }

    /// <summary>
    /// Shows a non-blocking tray balloon, used for hotkey registration conflicts.
    /// </summary>
    public void ShowWarning(string message) => ShowBalloon(message, ToolTipIcon.Warning);

    /// <summary>Shows a neutral tray balloon for a completed manual action.</summary>
    public void ShowInfo(string message) => ShowBalloon(message, ToolTipIcon.Info);

    private void ShowBalloon(string message, ToolTipIcon icon)
    {
        Dispatch(() =>
        {
            if (_disposed || string.IsNullOrWhiteSpace(message))
            {
                return;
            }

            _updateUrl = null;
            try
            {
                _notifyIcon.BalloonTipTitle = "FloatingLyrics";
                _notifyIcon.BalloonTipText = message;
                _notifyIcon.BalloonTipIcon = icon;
                _notifyIcon.ShowBalloonTip(5000);
            }
            catch (Exception ex)
            {
                // A failed balloon (e.g. shell not ready) must not raise another
                // unhandled exception or recurse through the global handler.
                AppLog.Error("Tray warning balloon failed.", ex);
            }
        });
    }

    /// <summary>
    /// Shows a system notification for a newer release; clicking the balloon
    /// opens the GitHub release page in the default browser.
    /// </summary>
    public void ShowUpdate(string tag, string releaseUrl)
    {
        Dispatch(() =>
        {
            if (_disposed || string.IsNullOrWhiteSpace(releaseUrl))
            {
                return;
            }

            _updateUrl = releaseUrl;
            try
            {
                _notifyIcon.BalloonTipTitle = $"FloatingLyrics {tag} 可用";
                _notifyIcon.BalloonTipText = "点击此通知前往 GitHub Release 页面下载更新。";
                _notifyIcon.BalloonTipIcon = ToolTipIcon.Info;
                _notifyIcon.ShowBalloonTip(10000);
            }
            catch (Exception ex)
            {
                AppLog.Error("Update balloon failed.", ex);
            }
        });
    }

    private void OnBalloonTipClicked(object? sender, EventArgs e)
    {
        Dispatch(() =>
        {
            var url = _updateUrl;
            _updateUrl = null;
            if (_disposed || string.IsNullOrWhiteSpace(url))
            {
                return;
            }

            try
            {
                Process.Start(new ProcessStartInfo(url) { UseShellExecute = true });
            }
            catch (Exception ex)
            {
                AppLog.Warn($"Update page could not be opened: {ex.Message}");
            }
        });
    }

    private void OnMouseUp(object? sender, MouseEventArgs e)
    {
        if (e.Button == MouseButtons.Right)
        {
            Dispatch(ShowMenu);
        }
    }

    private void ShowMenu()
    {
        if (_disposed)
        {
            return;
        }

        _menuWindow?.Close();

        var window = new AcrylicMenuWindow(_menu.Build());
        _menuWindow = window;
        window.Closed += (_, _) =>
        {
            if (ReferenceEquals(_menuWindow, window))
            {
                _menuWindow = null;
            }
        };

        // Hand the foreground to the menu host before showing so clicking
        // anywhere else deactivates and closes it.
        var handle = new WindowInteropHelper(window).EnsureHandle();
        if (handle != IntPtr.Zero)
        {
            NativeMethods.SetForegroundWindow(handle);
        }

        var cursor = Cursor.Position;
        var scale = GetScaleForPoint(cursor);
        window.ShowAt(cursor.X / scale, cursor.Y / scale);
    }

    private static double GetScaleForPoint(System.Drawing.Point point)
    {
        var monitor = NativeMethods.MonitorFromPoint(
            new NativePoint { X = point.X, Y = point.Y },
            NativeMethods.MonitorDefaultToNearest);
        if (monitor != IntPtr.Zero
            && NativeMethods.GetDpiForMonitor(monitor, 0, out var dpiX, out _) == 0
            && dpiX > 0)
        {
            return dpiX / 96.0;
        }

        return 1.0;
    }

    private void OnDoubleClick(object? sender, EventArgs e) => Dispatch(OpenSettings);

    private void OpenSettings()
    {
        AppLog.Info("Settings requested from tray.");
        _openSettings();
    }

    private void OnEngineStatusChanged(string status) => Dispatch(() => UpdateTooltip(status));

    private void UpdateTooltip(string status)
    {
        if (_disposed)
        {
            return;
        }

        _notifyIcon.Text = BuildTooltip(status);
    }

    private static string BuildTooltip(string status)
    {
        var text = string.IsNullOrWhiteSpace(status)
            ? "FloatingLyrics"
            : $"FloatingLyrics - {status}";
        return text.Length <= TooltipMaxLength ? text : text[..TooltipMaxLength];
    }

    private void Dispatch(Action action)
    {
        if (_disposed || _dispatcher.HasShutdownStarted || _dispatcher.HasShutdownFinished)
        {
            return;
        }

        if (_dispatcher.CheckAccess())
        {
            action();
        }
        else
        {
            _dispatcher.BeginInvoke(DispatcherPriority.Background, action);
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
        internal const int MonitorDefaultToNearest = 2;

        [DllImport("user32.dll")]
        internal static extern IntPtr MonitorFromPoint(NativePoint point, int flags);

        [DllImport("Shcore.dll")]
        internal static extern int GetDpiForMonitor(
            IntPtr monitor,
            int dpiType,
            out uint dpiX,
            out uint dpiY);

        [DllImport("user32.dll")]
        [return: MarshalAs(UnmanagedType.Bool)]
        internal static extern bool SetForegroundWindow(IntPtr hwnd);
    }
}
