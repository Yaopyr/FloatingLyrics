using System.ComponentModel;
using System.Windows;
using System.Windows.Threading;
using FloatingLyrics.App.Configuration;
using FloatingLyrics.App.Engine;
using FloatingLyrics.App.Infrastructure;
using FloatingLyrics.App.Overlay;
using FloatingLyrics.Core.Config;
using FloatingLyrics.Core.Netease;

namespace FloatingLyrics.App.Settings;

/// <summary>
/// Single settings window hosted by the WPF dispatcher. Closing it only hides
/// the window so the next request reuses the same instance. Tabs write through
/// <see cref="ConfigService"/>; this shell debounces <see cref="OverlayManager.RefreshStyle"/>
/// so slider drags do not thrash the overlay.
/// </summary>
public sealed partial class SettingsWindow : Window, IDisposable
{
    private static readonly TimeSpan RefreshDebounce = TimeSpan.FromMilliseconds(150);

    private readonly ConfigService _config;
    private readonly OverlayManager _overlay;
    private readonly MonitorService _monitors;
    private readonly LyricEngine _engine;
    private readonly NeteaseClient _netease;
    private readonly HotkeyManager _hotkeys;
    private readonly FullscreenService _fullscreen;
    private readonly DispatcherTimer _refreshTimer;
    private readonly AccountTab _accountTab;
    private bool _allowClose;
    private bool _disposed;

    public SettingsWindow(
        ConfigService config,
        OverlayManager overlay,
        MonitorService monitors,
        LyricEngine engine,
        NeteaseClient netease,
        HotkeyManager hotkeys,
        FullscreenService fullscreen)
    {
        _config = config ?? throw new ArgumentNullException(nameof(config));
        _overlay = overlay ?? throw new ArgumentNullException(nameof(overlay));
        _monitors = monitors ?? throw new ArgumentNullException(nameof(monitors));
        _engine = engine ?? throw new ArgumentNullException(nameof(engine));
        _netease = netease ?? throw new ArgumentNullException(nameof(netease));
        _hotkeys = hotkeys ?? throw new ArgumentNullException(nameof(hotkeys));
        _fullscreen = fullscreen ?? throw new ArgumentNullException(nameof(fullscreen));

        InitializeComponent();

        _refreshTimer = new DispatcherTimer(DispatcherPriority.Background)
        {
            Interval = RefreshDebounce,
        };
        _refreshTimer.Tick += OnRefreshTimerTick;

        ConfigPathText.Text = $"配置文件：{AppPaths.ConfigFile}";
        _accountTab = new AccountTab(_config, _netease, _engine, ShowSavedStatus);
        AccountTabItem.Content = _accountTab;
        AppearanceTabItem.Content = new AppearanceTab(_config, ShowSavedStatus);
        AnimationTabItem.Content = new AnimationTab(_config, ShowSavedStatus);
        LayoutTabItem.Content = new LayoutTab(_config, _monitors, ShowSavedStatus);
        SystemTabItem.Content = new SystemTab(_config, _hotkeys, _overlay, _fullscreen, ShowSavedStatus);
        AboutTabItem.Content = new AboutTab();

        _config.Changed += OnConfigChanged;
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
    }

    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        _allowClose = true;
        _config.Changed -= OnConfigChanged;
        _refreshTimer.Stop();
        _refreshTimer.Tick -= OnRefreshTimerTick;
        _accountTab.Dispose();
        StopPreview();
        Close();
    }

    private void OnConfigChanged(AppConfig config)
    {
        if (_disposed)
        {
            return;
        }

        // Coalesce bursts (slider drags, file watcher reloads) into one rebuild.
        _refreshTimer.Stop();
        _refreshTimer.Start();
    }

    private void OnRefreshTimerTick(object? sender, EventArgs e)
    {
        _refreshTimer.Stop();
        if (!_disposed)
        {
            _overlay.RefreshStyle();
        }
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
        StatusText.Text = "正在显示预览歌词";
    }

    private void StopPreview()
    {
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
}
