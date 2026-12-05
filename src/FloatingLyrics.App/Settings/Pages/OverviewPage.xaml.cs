using System.Windows;
using System.Windows.Controls;
using System.Windows.Threading;
using FloatingLyrics.App.Configuration;
using FloatingLyrics.App.Engine;
using FloatingLyrics.App.Overlay;
using FloatingLyrics.Core.Config;
using Wpf.Ui.Controls;
using Button = System.Windows.Controls.Button;

namespace FloatingLyrics.App.Settings.Pages;

public partial class OverviewPage : Page, IDisposable
{
    private readonly ConfigService _config;
    private readonly OverlayManager _overlay;
    private readonly LyricEngine _engine;
    private readonly Action<string, bool> _notify;
    private readonly DispatcherTimer _refreshTimer;
    private bool _loading = true;
    private bool _applying;
    private bool _disposed;

    public OverviewPage(
        ConfigService config,
        OverlayManager overlay,
        LyricEngine engine,
        Action<string, bool> notify)
    {
        _config = config ?? throw new ArgumentNullException(nameof(config));
        _overlay = overlay ?? throw new ArgumentNullException(nameof(overlay));
        _engine = engine ?? throw new ArgumentNullException(nameof(engine));
        _notify = notify ?? throw new ArgumentNullException(nameof(notify));

        InitializeComponent();
        VerticalAlignment = System.Windows.VerticalAlignment.Stretch;
        HorizontalAlignment = System.Windows.HorizontalAlignment.Stretch;

        LyricsVisibleSwitch.Checked += OnLyricsVisibleChanged;
        LyricsVisibleSwitch.Unchecked += OnLyricsVisibleChanged;
        TaskbarWidgetSwitch.Checked += OnQuickSettingChanged;
        TaskbarWidgetSwitch.Unchecked += OnQuickSettingChanged;
        TranslationSwitch.Checked += OnQuickSettingChanged;
        TranslationSwitch.Unchecked += OnQuickSettingChanged;

        _refreshTimer = new DispatcherTimer(DispatcherPriority.Background)
        {
            Interval = TimeSpan.FromSeconds(1),
        };
        _refreshTimer.Tick += (_, _) => RefreshSong();

        Loaded += OnLoaded;
        Unloaded += OnUnloaded;
        _loading = false;
    }

    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        _refreshTimer.Stop();
        Loaded -= OnLoaded;
        Unloaded -= OnUnloaded;
        _config.Changed -= OnConfigChanged;
        _engine.StatusChanged -= OnEngineStatusChanged;
    }

    private void OnLoaded(object sender, RoutedEventArgs e)
    {
        _config.Changed += OnConfigChanged;
        _engine.StatusChanged += OnEngineStatusChanged;
        LoadFromConfig();
        RefreshSong();
        _refreshTimer.Start();
    }

    private void OnUnloaded(object sender, RoutedEventArgs e)
    {
        _refreshTimer.Stop();
        _config.Changed -= OnConfigChanged;
        _engine.StatusChanged -= OnEngineStatusChanged;
    }

    private void OnConfigChanged(AppConfig config)
    {
        if (!_loading && !_applying)
        {
            LoadFromConfig();
        }
    }

    private void LoadFromConfig()
    {
        _loading = true;
        try
        {
            TaskbarWidgetSwitch.IsChecked = _config.Current.System.ShowTaskbarWidget;
            TranslationSwitch.IsChecked = _config.Current.Lyrics.ShowTranslation;
            LyricsVisibleSwitch.IsChecked = _overlay.IsUserVisible;
        }
        finally
        {
            _loading = false;
        }
    }

    private void RefreshSong()
    {
        if (_disposed)
        {
            return;
        }

        var sample = _engine.CurrentSample;
        TitleText.Text = sample is null
            ? "未检测到正在播放的歌曲"
            : string.IsNullOrWhiteSpace(sample.Title) ? "未知歌曲" : sample.Title;
        ArtistText.Text = sample is null
            ? "打开网易云音乐并开始播放，歌词会自动跟随。"
            : string.IsNullOrWhiteSpace(sample.Artist) ? "未知歌手" : sample.Artist;
        StatusText.Text = _engine.Status;

        if (LyricsVisibleSwitch.IsChecked != _overlay.IsUserVisible)
        {
            _loading = true;
            try
            {
                LyricsVisibleSwitch.IsChecked = _overlay.IsUserVisible;
            }
            finally
            {
                _loading = false;
            }
        }
    }

    private void OnEngineStatusChanged(string status) => Dispatcher.BeginInvoke(
        DispatcherPriority.Background,
        () =>
        {
            if (!_disposed)
            {
                StatusText.Text = status;
            }
        });

    private void OnLyricsVisibleChanged(object sender, RoutedEventArgs e)
    {
        if (!_loading)
        {
            _overlay.SetUserVisible(LyricsVisibleSwitch.IsChecked == true);
        }
    }

    private void OnQuickSettingChanged(object sender, RoutedEventArgs e)
    {
        if (_loading || _applying)
        {
            return;
        }

        _applying = true;
        try
        {
            _config.Update(config =>
            {
                config.System.ShowTaskbarWidget = TaskbarWidgetSwitch.IsChecked == true;
                config.Lyrics.ShowTranslation = TranslationSwitch.IsChecked == true;
            });
        }
        finally
        {
            _applying = false;
        }
    }

    private void OnPresetClick(object sender, RoutedEventArgs e)
    {
        if (sender is not Button { Tag: string tag }
            || !Enum.TryParse<SettingsStylePreset>(tag, out var preset))
        {
            return;
        }

        _applying = true;
        try
        {
            _config.Update(config => SettingsStylePresets.Apply(config, preset));
        }
        finally
        {
            _applying = false;
        }

        var name = preset switch
        {
            SettingsStylePreset.Clean => "简洁清晰",
            SettingsStylePreset.Floating => "轻盈漂浮",
            SettingsStylePreset.Glitch => "故障艺术",
            _ => "自定义",
        };
        _notify($"已应用「{name}」预设", false);
    }
}
