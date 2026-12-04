using System.Windows;
using System.Windows.Controls;
using System.Windows.Threading;
using FloatingLyrics.App.Configuration;
using FloatingLyrics.App.Engine;
using FloatingLyrics.App.Settings.Controls;
using FloatingLyrics.Core.Config;

namespace FloatingLyrics.App.Settings.Pages;

/// <summary>
/// Playback settings: current song diagnostics, rematch, sync offset and the
/// experimental any-player follow switch. The current-song refresh timer only
/// runs while the page is loaded and visible; all state lives on the dispatcher
/// thread.
/// </summary>
public partial class PlaybackPage : SettingsPageBase, IDisposable
{
    private static readonly TimeSpan SongRefreshInterval = TimeSpan.FromSeconds(1);

    private static readonly SettingOption[] SplitModeOptions =
    [
        new("自动：中文按字，英文按词", LyricSplitMode.Auto),
        new("始终按字", LyricSplitMode.Character),
        new("始终按词", LyricSplitMode.Word),
    ];

    private readonly LyricEngine _engine;
    private readonly DispatcherTimer _songTimer;

    private bool _loading = true;
    private bool _applying;
    private bool _disposed;
    private bool _lastNoSample;

    public PlaybackPage(ConfigService config, LyricEngine engine, Action<string, bool> notify)
        : base(config, notify)
    {
        _engine = engine ?? throw new ArgumentNullException(nameof(engine));

        InitializeComponent();

        NumericField.Wire(SyncOffsetSlider, SyncOffsetBox);
        SyncOffsetBox.ValueChanged += (_, _) => OnSyncOffsetChanged();
        SplitModeBox.ItemsSource = SplitModeOptions;
        TranslationSwitch.Checked += OnLyricSettingChanged;
        TranslationSwitch.Unchecked += OnLyricSettingChanged;
        ShowTaskbarWidgetSwitch.Checked += OnLyricSettingChanged;
        ShowTaskbarWidgetSwitch.Unchecked += OnLyricSettingChanged;

        _songTimer = new DispatcherTimer(DispatcherPriority.Background) { Interval = SongRefreshInterval };
        _songTimer.Tick += OnSongTick;

        Loaded += OnLoaded;
        Unloaded += OnUnloaded;
        IsVisibleChanged += OnIsVisibleChanged;
        _loading = false;
    }

    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        Loaded -= OnLoaded;
        Unloaded -= OnUnloaded;
        IsVisibleChanged -= OnIsVisibleChanged;
        Config.Changed -= OnConfigChanged;
        _engine.StatusChanged -= OnEngineStatusChanged;

        StopSongTimer();
    }

    protected override string SectionTitle => "播放与歌词";

    protected override void ResetScope(AppConfig config) =>
        SettingsResetScopes.ResetPlayback(config);

    protected override void ReloadFromConfig() => LoadFromConfig();

    private async void OnResetPageClick(object sender, RoutedEventArgs e) => await ResetPageAsync();

    private void OnLoaded(object sender, RoutedEventArgs e)
    {
        Config.Changed += OnConfigChanged;
        _engine.StatusChanged += OnEngineStatusChanged;
        LoadFromConfig();
        RefreshSong();
        StartSongTimer();
    }

    private void OnUnloaded(object sender, RoutedEventArgs e)
    {
        Config.Changed -= OnConfigChanged;
        _engine.StatusChanged -= OnEngineStatusChanged;
        StopSongTimer();
    }

    private void OnIsVisibleChanged(object sender, DependencyPropertyChangedEventArgs e)
    {
        if (_disposed)
        {
            return;
        }

        if (IsVisible)
        {
            StartSongTimer();
        }
        else
        {
            StopSongTimer();
        }
    }

    private void OnConfigChanged(AppConfig config)
    {
        if (_loading || _applying)
        {
            return;
        }

        LoadFromConfig();
    }

    private void LoadFromConfig()
    {
        _loading = true;
        try
        {
            SyncOffsetBox.Value = Config.Current.Lyrics.SyncOffsetSeconds;
            SyncOffsetSlider.Value = Config.Current.Lyrics.SyncOffsetSeconds;
            NeteaseSourceRadio.IsChecked = !Config.Current.System.FollowAnyPlayer;
            AnyPlayerSourceRadio.IsChecked = Config.Current.System.FollowAnyPlayer;
            SplitModeBox.SelectedValue = Config.Current.Lyrics.SplitMode;
            TranslationSwitch.IsChecked = Config.Current.Lyrics.ShowTranslation;
            ShowTaskbarWidgetSwitch.IsChecked = Config.Current.System.ShowTaskbarWidget;
        }
        finally
        {
            _loading = false;
        }
    }

    private void OnRematchClick(object sender, RoutedEventArgs e)
    {
        if (_disposed)
        {
            return;
        }

        if (_engine.CurrentSample is null)
        {
            SongStatusText.Text = "当前没有正在播放的歌曲，无法重新匹配";
            return;
        }

        _engine.RematchCurrentSong();
        SongStatusText.Text = "正在重新匹配…";
    }

    private void OnSyncOffsetChanged()
    {
        if (_loading || _applying)
        {
            return;
        }

        if (SyncOffsetBox.Value is null)
        {
            // An empty box must restore the stored offset instead of writing 0.
            _loading = true;
            try
            {
                SyncOffsetBox.Value = Config.Current.Lyrics.SyncOffsetSeconds;
            }
            finally
            {
                _loading = false;
            }

            return;
        }

        var offset = Math.Round(SyncOffsetBox.Value ?? Config.Current.Lyrics.SyncOffsetSeconds, 1);
        _applying = true;
        try
        {
            Config.Update(config => config.Lyrics.SyncOffsetSeconds = offset);
        }
        finally
        {
            _applying = false;
        }
    }

    private void OnResetSyncOffsetClick(object sender, RoutedEventArgs e)
    {
        if (_loading || _applying)
        {
            return;
        }

        SyncOffsetBox.Value = 0;
    }

    private void OnFollowAnyPlayerChanged(object? sender, RoutedEventArgs e)
    {
        if (_loading || _applying)
        {
            return;
        }

        var followAnyPlayer = AnyPlayerSourceRadio.IsChecked == true;
        _applying = true;
        try
        {
            Config.Update(config => config.System.FollowAnyPlayer = followAnyPlayer);
        }
        finally
        {
            _applying = false;
        }
    }

    private void OnLyricSelectionChanged(object sender, SelectionChangedEventArgs e) =>
        ApplyLyricSettings();

    private void OnLyricSettingChanged(object? sender, RoutedEventArgs e) => ApplyLyricSettings();

    private void ApplyLyricSettings()
    {
        if (_loading || _applying)
        {
            return;
        }

        _applying = true;
        try
        {
            Config.Update(config =>
            {
                if (SplitModeBox.SelectedValue is LyricSplitMode splitMode)
                {
                    config.Lyrics.SplitMode = splitMode;
                }

                config.Lyrics.ShowTranslation = TranslationSwitch.IsChecked == true;
                config.System.ShowTaskbarWidget = ShowTaskbarWidgetSwitch.IsChecked == true;
            });
        }
        finally
        {
            _applying = false;
        }
    }

    private void OnEngineStatusChanged(string status) => Dispatch(() =>
    {
        if (!_disposed)
        {
            SongStatusText.Text = status;
        }
    });

    private void OnSongTick(object? sender, EventArgs e) => RefreshSong();

    private void RefreshSong()
    {
        if (_disposed)
        {
            return;
        }

        var sample = _engine.CurrentSample;
        var noSample = sample is null;
        if (noSample != _lastNoSample)
        {
            // Only react to transitions so the user can dismiss the guidance
            // bar while no song is playing without it reopening every second.
            _lastNoSample = noSample;
            SmtcInfoBar.IsOpen = noSample;
        }

        if (sample is null)
        {
            TitleText.Text = "未检测到正在播放的歌曲";
            ArtistText.Text = string.Empty;
            SourceIdText.Text = "—";
        }
        else
        {
            TitleText.Text = string.IsNullOrWhiteSpace(sample.Title) ? "未知歌曲" : sample.Title;
            ArtistText.Text = string.IsNullOrWhiteSpace(sample.Artist) ? "未知歌手" : sample.Artist;
            SourceIdText.Text = string.IsNullOrWhiteSpace(sample.SourceId) ? "—" : sample.SourceId;
        }

        SongStatusText.Text = _engine.Status;
    }

    private void StartSongTimer()
    {
        if (!_disposed && !_songTimer.IsEnabled)
        {
            _songTimer.Start();
        }
    }

    private void StopSongTimer() => _songTimer.Stop();

    private void Dispatch(Action action)
    {
        if (_disposed || Dispatcher.HasShutdownStarted || Dispatcher.HasShutdownFinished)
        {
            return;
        }

        if (Dispatcher.CheckAccess())
        {
            action();
        }
        else
        {
            Dispatcher.BeginInvoke(DispatcherPriority.Background, action);
        }
    }
}
