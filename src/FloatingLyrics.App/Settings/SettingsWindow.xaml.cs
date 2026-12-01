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
using FloatingLyrics.App.Settings.Pages;
using Brush = System.Windows.Media.Brush;
using MessageBox = System.Windows.MessageBox;

namespace FloatingLyrics.App.Settings;

/// <summary>
/// One settings section: the rail glyph/label plus the page header copy. The
/// navigation rail and the fixed page header both read this single list.
/// </summary>
public sealed record NavItem(string Glyph, string Label, string Title, string Description);

/// <summary>
/// Settings window hosted by the WPF dispatcher. The window is destroyed when
/// the user closes it: preview stops, the idle glyph cache is cleared and the
/// pages unsubscribe before the app drops its reference, so the next request
/// builds a fresh instance. The shell is a custom borderless acrylic
/// window with fluent-style navigation; each page lives in a named content
/// host and is created the first time it is navigated to. Pages write through
/// <see cref="ConfigService"/>; the app host debounces
/// <see cref="OverlayManager.RefreshStyle"/> so slider drags do not thrash the
/// overlay.
/// </summary>
public sealed partial class SettingsWindow : Window, IDisposable
{
    /// <summary>Navigation entries in display order; index maps to a content host.</summary>
    public IReadOnlyList<NavItem> NavItems { get; } = new NavItem[]
    {
        new("\uE768", "播放", "播放", "查看正在播放的歌曲、重新匹配歌词并校正同步偏移。"),
        new("\uE790", "外观", "外观", "调整字体、配色、描边与光晕，让歌词更贴合桌面。"),
        new("\uE945", "动效", "动效", "配置歌词的入场、退场与漂浮节奏。"),
        new("\uE8A9", "布局", "布局", "设定同屏句数、边距、显示器与任务栏小组件。"),
        new("\uE713", "系统", "系统", "管理窗口行为、全局热键与更新维护。"),
    };

    private readonly ConfigService _config;
    private readonly OverlayManager _overlay;
    private readonly MonitorService _monitors;
    private readonly LyricEngine _engine;
    private readonly HotkeyManager _hotkeys;
    private PlaybackPage? _playbackPage;
    private AppearancePage? _appearancePage;
    private AnimationPage? _animationPage;
    private LayoutPage? _layoutPage;
    private SystemPage? _systemPage;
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
        _config = config ?? throw new ArgumentNullException(nameof(config));
        _overlay = overlay ?? throw new ArgumentNullException(nameof(overlay));
        _monitors = monitors ?? throw new ArgumentNullException(nameof(monitors));
        _engine = engine ?? throw new ArgumentNullException(nameof(engine));
        _hotkeys = hotkeys ?? throw new ArgumentNullException(nameof(hotkeys));

        InitializeComponent();

        ConfigPathText.Text = $"配置文件：{AppPaths.ConfigFile}";
        SidebarConfigPathText.Text = AppPaths.ConfigFile;
        SidebarConfigPathText.ToolTip = AppPaths.ConfigFile;
        SidebarVersionText.Text = $"版本 {GetVersion()}";

        NavList.ItemsSource = NavItems;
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
        StopPreview();
        _overlay.ClearIdleGlyphCache();

        // Detach the hosted pages before the window goes away. Their Unloaded
        // handlers unsubscribe from the long-lived config/monitor services, so
        // WPF can collect the whole page tree instead of keeping it alive.
        PlaybackContentHost.Children.Clear();
        AppearanceContentHost.Children.Clear();
        AnimationContentHost.Children.Clear();
        LayoutContentHost.Children.Clear();
        SystemContentHost.Children.Clear();

        _playbackPage?.Dispose();
        _playbackPage = null;
        _appearancePage = null;
        _animationPage = null;
        _layoutPage = null;
        _systemPage = null;
    }

    private void OnWindowClosed(object? sender, EventArgs e)
    {
        _closed = true;
        _disposed = true;
        Cleanup();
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
        EnsurePage(index);

        PlaybackContentHost.Visibility = index == 0 ? Visibility.Visible : Visibility.Collapsed;
        AppearanceContentHost.Visibility = index == 1 ? Visibility.Visible : Visibility.Collapsed;
        AnimationContentHost.Visibility = index == 2 ? Visibility.Visible : Visibility.Collapsed;
        LayoutContentHost.Visibility = index == 3 ? Visibility.Visible : Visibility.Collapsed;
        SystemContentHost.Visibility = index == 4 ? Visibility.Visible : Visibility.Collapsed;

        if (index >= 0 && index < NavItems.Count)
        {
            PageTitleText.Text = NavItems[index].Title;
            PageDescriptionText.Text = NavItems[index].Description;
        }

        RestorePageButton.IsEnabled = index >= 0 && index < NavItems.Count;

        // The hosts share one scroll viewer, so reset the offset per page.
        ContentScrollViewer.ScrollToTop();
    }

    /// <summary>
    /// Creates the page the first time it is navigated to and keeps it alive so
    /// switching pages does not rebuild controls or re-read fonts.
    /// </summary>
    private void EnsurePage(int index)
    {
        switch (index)
        {
            case 0 when _playbackPage is null:
                _playbackPage = new PlaybackPage(_config, _engine, ShowSavedStatus);
                PlaybackContentHost.Children.Add(_playbackPage);
                break;
            case 1 when _appearancePage is null:
                _appearancePage = new AppearancePage(_config, ShowSavedStatus);
                AppearanceContentHost.Children.Add(_appearancePage);
                break;
            case 2 when _animationPage is null:
                _animationPage = new AnimationPage(_config, ShowSavedStatus);
                AnimationContentHost.Children.Add(_animationPage);
                break;
            case 3 when _layoutPage is null:
                _layoutPage = new LayoutPage(_config, _monitors, ShowSavedStatus);
                LayoutContentHost.Children.Add(_layoutPage);
                break;
            case 4 when _systemPage is null:
                _systemPage = new SystemPage(_config, _hotkeys, ShowSavedStatus);
                SystemContentHost.Children.Add(_systemPage);
                break;
        }
    }

    private void OnRestorePageClick(object sender, RoutedEventArgs e)
    {
        if (_disposed)
        {
            return;
        }

        var index = NavList.SelectedIndex;
        if (index < 0 || index >= NavItems.Count)
        {
            return;
        }

        var section = NavItems[index].Label;

        var confirmed = MessageBox.Show(
            this,
            $"将只恢复「{section}」设置为默认值，确定继续吗？",
            "恢复本页默认",
            MessageBoxButton.YesNo,
            MessageBoxImage.Warning,
            MessageBoxResult.No) == MessageBoxResult.Yes;
        if (!confirmed)
        {
            return;
        }

        switch (index)
        {
            case 0:
                _config.Update(SettingsResetScopes.ResetPlayback);
                break;
            case 1:
                _config.Update(SettingsResetScopes.ResetAppearance);
                break;
            case 2:
                _config.Update(SettingsResetScopes.ResetAnimation);
                break;
            case 3:
                _config.Update(SettingsResetScopes.ResetLayout);
                break;
            case 4:
                // Defaults have autostart off; clear the Run entry before the
                // page reloads so it does not briefly show the stale state.
                if (AutoStart.IsEnabled())
                {
                    AutoStart.SetEnabled(false);
                }

                _config.Update(SettingsResetScopes.ResetSystem);
                _systemPage?.ReloadFromConfig();
                break;
        }

        StatusText.Text = $"已恢复「{section}」默认设置 · {DateTime.Now:HH:mm:ss}";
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
