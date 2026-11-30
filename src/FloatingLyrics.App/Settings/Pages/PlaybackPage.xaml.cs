using System.Windows;
using System.Windows.Threading;
using FloatingLyrics.App.Configuration;
using FloatingLyrics.App.Engine;
using FloatingLyrics.Core.Config;
using UserControl = System.Windows.Controls.UserControl;

namespace FloatingLyrics.App.Settings.Pages;

/// <summary>
/// Playback settings: current song diagnostics, rematch, sync offset and the
/// experimental any-player follow switch. The current-song refresh timer only
/// runs while the page is loaded and visible; all state lives on the dispatcher
/// thread.
/// </summary>
public partial class PlaybackPage : UserControl, IDisposable
{
    private static readonly TimeSpan SongRefreshInterval = TimeSpan.FromSeconds(1);

    private readonly ConfigService _config;
    private readonly LyricEngine _engine;
    private readonly Action _onSaved;
    private readonly DispatcherTimer _songTimer;

    private bool _loading = true;
    private bool _applying;
    private bool _disposed;
    private bool _lastNoSample;

    public PlaybackPage(ConfigService config, LyricEngine engine, Action onSaved)
    {
        _config = config ?? throw new ArgumentNullException(nameof(config));
        _engine = engine ?? throw new ArgumentNullException(nameof(engine));
        _onSaved = onSaved ?? throw new ArgumentNullException(nameof(onSaved));

        InitializeComponent();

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
        _config.Changed -= OnConfigChanged;
        _engine.StatusChanged -= OnEngineStatusChanged;

        StopSongTimer();
    }

    private void OnLoaded(object sender, RoutedEventArgs e)
    {
        _config.Changed += OnConfigChanged;
        _engine.StatusChanged += OnEngineStatusChanged;
        LoadFromConfig();
        RefreshSong();
        StartSongTimer();
    }

    private void OnUnloaded(object sender, RoutedEventArgs e)
    {
        _config.Changed -= OnConfigChanged;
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
            SyncOffsetRow.Value = _config.Current.Lyrics.SyncOffsetSeconds;
            FollowAnyPlayerSwitch.IsOn = _config.Current.System.FollowAnyPlayer;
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

    private void OnSyncOffsetChanged(object sender, double e)
    {
        if (_loading || _applying)
        {
            return;
        }

        var offset = Math.Round(SyncOffsetRow.Value, 1);
        _applying = true;
        try
        {
            _config.Update(config => config.Lyrics.SyncOffsetSeconds = offset);
        }
        finally
        {
            _applying = false;
        }

        _onSaved();
    }

    private void OnFollowAnyPlayerChanged(object sender, RoutedPropertyChangedEventArgs<bool> e)
    {
        if (_loading || _applying)
        {
            return;
        }

        var followAnyPlayer = FollowAnyPlayerSwitch.IsOn;
        _applying = true;
        try
        {
            _config.Update(config => config.System.FollowAnyPlayer = followAnyPlayer);
        }
        finally
        {
            _applying = false;
        }

        _onSaved();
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
