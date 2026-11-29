using System.ComponentModel;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using FloatingLyrics.App.Configuration;
using FloatingLyrics.App.Engine;
using FloatingLyrics.App.Infrastructure;
using FloatingLyrics.App.Overlay;
using Brush = System.Windows.Media.Brush;

namespace FloatingLyrics.App.Settings;

/// <summary>
/// Single settings window hosted by the WPF dispatcher. Closing it only hides
/// the window so the next request reuses the same instance. The shell is a
/// custom borderless acrylic window with sidebar navigation; the pages are
/// kept alive in a content host and shown by toggling visibility. Tabs write
/// through <see cref="ConfigService"/>; the app host debounces
/// <see cref="OverlayManager.RefreshStyle"/> so slider drags do not thrash the
/// overlay.
/// </summary>
public sealed partial class SettingsWindow : Window, IDisposable
{
    private readonly ConfigService _config;
    private readonly OverlayManager _overlay;
    private readonly MonitorService _monitors;
    private readonly LyricEngine _engine;
    private readonly HotkeyManager _hotkeys;
    private readonly FullscreenService _fullscreen;
    private readonly PlaybackTab _playbackTab;
    private bool _allowClose;
    private bool _disposed;

    public SettingsWindow(
        ConfigService config,
        OverlayManager overlay,
        MonitorService monitors,
        LyricEngine engine,
        HotkeyManager hotkeys,
        FullscreenService fullscreen)
    {
        _config = config ?? throw new ArgumentNullException(nameof(config));
        _overlay = overlay ?? throw new ArgumentNullException(nameof(overlay));
        _monitors = monitors ?? throw new ArgumentNullException(nameof(monitors));
        _engine = engine ?? throw new ArgumentNullException(nameof(engine));
        _hotkeys = hotkeys ?? throw new ArgumentNullException(nameof(hotkeys));
        _fullscreen = fullscreen ?? throw new ArgumentNullException(nameof(fullscreen));

        InitializeComponent();

        ConfigPathText.Text = $"配置文件：{AppPaths.ConfigFile}";
        SidebarConfigPathText.Text = AppPaths.ConfigFile;
        SidebarConfigPathText.ToolTip = AppPaths.ConfigFile;
        SidebarVersionText.Text = $"版本 {GetVersion()}";

        _playbackTab = new PlaybackTab(_config, _engine, ShowSavedStatus);
        PlaybackContentHost.Children.Add(_playbackTab);
        AppearanceContentHost.Children.Add(new AppearanceTab(_config, ShowSavedStatus));
        AnimationContentHost.Children.Add(new AnimationTab(_config, ShowSavedStatus));
        LayoutContentHost.Children.Add(new LayoutTab(_config, _monitors, ShowSavedStatus));
        SystemContentHost.Children.Add(new SystemTab(_config, _hotkeys, _overlay, _fullscreen, ShowSavedStatus));

        NavList.SelectedIndex = 0;
        ShowContent(0);

        SourceInitialized += OnSourceInitialized;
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

    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        _allowClose = true;
        _playbackTab.Dispose();
        StopPreview();
        Close();
    }

    private static string GetVersion()
    {
        var assembly = typeof(SettingsWindow).Assembly;
        var informational = assembly
            .GetCustomAttribute<AssemblyInformationalVersionAttribute>()
            ?.InformationalVersion;
        if (!string.IsNullOrWhiteSpace(informational))
        {
            return informational.Split('+')[0];
        }

        return assembly.GetName().Version?.ToString(3) ?? "1.0.0";
    }

    private void OnSourceInitialized(object? sender, EventArgs e)
    {
        var acrylic = AcrylicBackdrop.Apply(this);
        RootSurface.Background = (Brush)FindResource(
            acrylic ? "BrushSurfaceAcrylic" : "BrushSurfaceFallback");
    }

    private void OnNavSelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (NavList.SelectedIndex >= 0)
        {
            ShowContent(NavList.SelectedIndex);
        }
    }

    private void ShowContent(int index)
    {
        PlaybackContentHost.Visibility = index == 0 ? Visibility.Visible : Visibility.Collapsed;
        AppearanceContentHost.Visibility = index == 1 ? Visibility.Visible : Visibility.Collapsed;
        AnimationContentHost.Visibility = index == 2 ? Visibility.Visible : Visibility.Collapsed;
        LayoutContentHost.Visibility = index == 3 ? Visibility.Visible : Visibility.Collapsed;
        SystemContentHost.Visibility = index == 4 ? Visibility.Visible : Visibility.Collapsed;
    }

    private void OnTitleBarMouseLeftButtonDown(object sender, MouseButtonEventArgs e)
    {
        if (e.ButtonState != MouseButtonState.Pressed)
        {
            return;
        }

        try
        {
            DragMove();
        }
        catch (InvalidOperationException)
        {
            // The mouse button was released before the drag could start.
        }
    }

    private void OnMinimizeClick(object sender, RoutedEventArgs e) =>
        WindowState = WindowState.Minimized;

    private void OnCloseClick(object sender, RoutedEventArgs e) => Close();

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
        StatusText.Text = "正在显示预览歌词";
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
        StatusText.Text = "就绪";
    }

    private void ShowSavedStatus()
    {
        StatusText.Text = $"已保存 · {DateTime.Now:HH:mm:ss}";
    }

    private void OnWindowClosing(object? sender, CancelEventArgs e)
    {
        if (_allowClose)
        {
            return;
        }

        e.Cancel = true;
        StopPreview();
        _overlay.ClearIdleGlyphCache();
        Hide();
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
