using System.ComponentModel;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Interop;
using FloatingLyrics.App.Configuration;
using FloatingLyrics.App.Engine;
using FloatingLyrics.App.Infrastructure;
using FloatingLyrics.App.Overlay;
using FloatingLyrics.App.Settings.Pages;
using Wpf.Ui;
using Wpf.Ui.Appearance;
using Wpf.Ui.Controls;

namespace FloatingLyrics.App.Settings;

/// <summary>
/// Settings window hosted by the WPF dispatcher. The window is destroyed when
/// the user closes it: preview stops, the idle glyph cache is cleared and the
/// pages unsubscribe before the app drops its reference, so the next request
/// builds a fresh instance. The shell is a FluentWindow whose NavigationView
/// hosts one page per section; <see cref="SettingsPageProvider"/> creates each
/// page on first navigation and keeps it alive. Pages write through
/// <see cref="ConfigService"/>; the app host debounces
/// <see cref="OverlayManager.RefreshStyle"/> so slider drags do not thrash the
/// overlay.
/// </summary>
public sealed partial class SettingsWindow : FluentWindow, IDisposable
{
    private readonly OverlayManager _overlay;
    private readonly SettingsPageProvider _pageProvider;
    private readonly SnackbarService _snackbar;
    private bool _disposed;
    private bool _closed;
    private bool _cleanedUp;

    public SettingsWindow(
        ConfigService config,
        OverlayManager overlay,
        MonitorService monitors,
        LyricEngine engine,
        HotkeyManager hotkeys)
    {
        _overlay = overlay ?? throw new ArgumentNullException(nameof(overlay));

        InitializeComponent();

        _pageProvider = new SettingsPageProvider(config, monitors, engine, hotkeys, Notify);
        RootNavigation.SetPageProviderService(_pageProvider);

        _snackbar = new SnackbarService();
        _snackbar.SetSnackbarPresenter(SnackbarPresenter);

        // WPF-UI's theme watcher writes ApplicationBackgroundBrush into
        // Application.Current.MainWindow; with no explicit MainWindow that is
        // the first-created window (overlay/taskbar widget), which it paints
        // opaque white. Target this window instead.
        System.Windows.Application.Current.MainWindow = this;
        SystemThemeWatcher.Watch(this);
        Loaded += (_, _) =>
        {
            // The NavigationView content Frame must stretch its page too;
            // otherwise it sizes to the page's content and nothing scrolls.
            RootNavigation.ApplyTemplate();
            if (RootNavigation.Template.FindName("PART_NavigationViewContentPresenter", RootNavigation) is Frame frame)
            {
                frame.VerticalContentAlignment = System.Windows.VerticalAlignment.Stretch;
                frame.HorizontalContentAlignment = System.Windows.HorizontalAlignment.Stretch;
            }

            RootNavigation.Navigate(typeof(PlaybackPage));
        };
    }

    /// <summary>Shows the window and brings it to the foreground without making it topmost.</summary>
    public void ShowOrActivate()
    {
        if (_disposed)
        {
            return;
        }

        if (!IsVisible)
        {
            Show();
        }

        if (WindowState == WindowState.Minimized)
        {
            WindowState = WindowState.Normal;
        }

        PreviewButton.Content = _overlay.IsPreviewVisible ? "停止预览" : "实时预览";
        Activate();
        BringToFront();
    }

    private void BringToFront()
    {
        var handle = new WindowInteropHelper(this).Handle;
        if (handle == IntPtr.Zero)
        {
            return;
        }

        // A global-hotkey/background process can be denied foreground rights.
        // Attach to the current foreground thread, raise the window above a
        // maximized app, then detach so no input state leaks.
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
            NativeMethods.ShowWindow(handle, NativeMethods.SwRestore);
            NativeMethods.SetWindowPos(
                handle,
                NativeMethods.HwndTopmost,
                0,
                0,
                0,
                0,
                NativeMethods.SwpNoMove | NativeMethods.SwpNoSize | NativeMethods.SwpShowWindow);
            NativeMethods.SetWindowPos(
                handle,
                NativeMethods.HwndNoTopmost,
                0,
                0,
                0,
                0,
                NativeMethods.SwpNoMove | NativeMethods.SwpNoSize | NativeMethods.SwpShowWindow);
            NativeMethods.BringWindowToTop(handle);
            NativeMethods.SetForegroundWindow(handle);
            Activate();
        }
        finally
        {
            if (attached)
            {
                NativeMethods.AttachThreadInput(currentThread, foregroundThread, false);
            }
        }
    }

    /// <summary>
    /// Tears the window down for app shutdown. Safe to call more than once and
    /// safe after the user already closed the window; it never hides.
    /// </summary>
    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        Cleanup();

        if (_closed)
        {
            return;
        }

        try
        {
            Close();
        }
        catch (InvalidOperationException ex)
        {
            // The window may already be tearing down on another path.
            AppLog.Warn($"Settings window could not be closed: {ex.Message}");
        }
    }

    private void Cleanup()
    {
        if (_cleanedUp)
        {
            return;
        }

        _cleanedUp = true;
        _pageProvider.Dispose();
        _overlay.ClearIdleGlyphCache();
        StopPreview();
    }

    private void OnWindowClosing(object? sender, CancelEventArgs e)
    {
        if (IsLoaded)
        {
            SystemThemeWatcher.UnWatch(this);
        }
    }

    private void OnWindowClosed(object? sender, EventArgs e)
    {
        _closed = true;
        _disposed = true;
        Cleanup();
    }

    private void Notify(string message, bool isError)
    {
        _snackbar.Show(
            isError ? "错误" : "提示",
            message,
            isError ? ControlAppearance.Danger : ControlAppearance.Success,
            new SymbolIcon(isError ? SymbolRegular.ErrorCircle24 : SymbolRegular.CheckmarkCircle24),
            TimeSpan.FromSeconds(2));
    }

    private void OnPreviewClick(object sender, RoutedEventArgs e)
    {
        if (_disposed)
        {
            return;
        }

        if (_overlay.IsPreviewVisible)
        {
            StopPreview();
            return;
        }

        _overlay.ShowPreview("让歌词漂浮在屏幕之上", "实时预览");
        PreviewButton.Content = "停止预览";
    }

    private void StopPreview()
    {
        // A XAML load failure can leave the generated fields unset; closing the
        // partially constructed window must not throw a second exception.
        if (!IsInitialized)
        {
            return;
        }

        PreviewButton.Content = "实时预览";
        _overlay.StopPreview();
    }

    private static class NativeMethods
    {
        internal const int SwRestore = 9;
        internal static readonly IntPtr HwndTopmost = new(-1);
        internal static readonly IntPtr HwndNoTopmost = new(-2);
        internal const uint SwpNoMove = 0x0002;
        internal const uint SwpNoSize = 0x0001;
        internal const uint SwpShowWindow = 0x0040;

        [DllImport("user32.dll")]
        [return: MarshalAs(UnmanagedType.Bool)]
        internal static extern bool ShowWindow(IntPtr hWnd, int nCmdShow);

        [DllImport("user32.dll")]
        [return: MarshalAs(UnmanagedType.Bool)]
        internal static extern bool SetForegroundWindow(IntPtr hWnd);

        [DllImport("user32.dll")]
        internal static extern IntPtr GetForegroundWindow();

        [DllImport("user32.dll")]
        internal static extern uint GetWindowThreadProcessId(IntPtr hWnd, out uint processId);

        [DllImport("kernel32.dll")]
        internal static extern uint GetCurrentThreadId();

        [DllImport("user32.dll")]
        [return: MarshalAs(UnmanagedType.Bool)]
        internal static extern bool AttachThreadInput(uint idAttach, uint idAttachTo, bool attach);

        [DllImport("user32.dll")]
        [return: MarshalAs(UnmanagedType.Bool)]
        internal static extern bool SetWindowPos(
            IntPtr hWnd, IntPtr hWndInsertAfter, int x, int y, int cx, int cy, uint flags);

        [DllImport("user32.dll")]
        [return: MarshalAs(UnmanagedType.Bool)]
        internal static extern bool BringWindowToTop(IntPtr hWnd);
    }
}
