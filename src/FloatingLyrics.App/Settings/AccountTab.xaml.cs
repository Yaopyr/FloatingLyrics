using System.IO;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using FloatingLyrics.App.Configuration;
using FloatingLyrics.App.Engine;
using FloatingLyrics.App.Infrastructure;
using FloatingLyrics.Core.Config;
using FloatingLyrics.Core.Netease;
using QRCoder;
using Brush = System.Windows.Media.Brush;
using Color = System.Windows.Media.Color;
using UserControl = System.Windows.Controls.UserControl;

namespace FloatingLyrics.App.Settings;

/// <summary>
/// Account and playback settings: QR login against the NetEase web API, current
/// song diagnostics, rematch, sync offset and the experimental any-player
/// follow switch. QR polling only runs while the tab is loaded and visible;
/// every timer stops when the tab is hidden and all state lives on the
/// dispatcher thread.
/// </summary>
public partial class AccountTab : UserControl, IDisposable
{
    private const string DefaultQrHint = "点击“扫码登录”，使用网易云音乐 App 扫描二维码。";
    private const int MaxExpiredAutoRefresh = 2;

    private static readonly TimeSpan PollInterval = TimeSpan.FromSeconds(2);
    private static readonly TimeSpan SongRefreshInterval = TimeSpan.FromSeconds(1);
    private static readonly Brush SuccessBrush = new SolidColorBrush(Color.FromRgb(0x2E, 0x7D, 0x32));
    private static readonly Brush MutedBrush = new SolidColorBrush(Color.FromRgb(0x7A, 0x85, 0x93));
    private static readonly Brush ErrorBrush = new SolidColorBrush(Color.FromRgb(0xB0, 0x3A, 0x2E));

    private readonly ConfigService _config;
    private readonly NeteaseClient _netease;
    private readonly LyricEngine _engine;
    private readonly Action _onSaved;
    private readonly DispatcherTimer _pollTimer;
    private readonly DispatcherTimer _songTimer;
    private readonly CancellationTokenSource _lifetime = new();

    private CancellationTokenSource? _pollCancellation;
    private QrLoginSession? _session;
    private int _scanGeneration;
    private int _expiredAutoRefreshCount;
    private bool _loading = true;
    private bool _applying;
    private bool _polling;
    private bool _scanning;
    private bool _disposed;

    public AccountTab(ConfigService config, NeteaseClient netease, LyricEngine engine, Action onSaved)
    {
        _config = config ?? throw new ArgumentNullException(nameof(config));
        _netease = netease ?? throw new ArgumentNullException(nameof(netease));
        _engine = engine ?? throw new ArgumentNullException(nameof(engine));
        _onSaved = onSaved ?? throw new ArgumentNullException(nameof(onSaved));

        InitializeComponent();

        _pollTimer = new DispatcherTimer(DispatcherPriority.Background) { Interval = PollInterval };
        _pollTimer.Tick += OnPollTick;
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
        StopPolling();
        _lifetime.Cancel();
        _lifetime.Dispose();
    }

    private void OnLoaded(object sender, RoutedEventArgs e)
    {
        _config.Changed += OnConfigChanged;
        _engine.StatusChanged += OnEngineStatusChanged;
        LoadFromConfig();
        RefreshLoginControls();
        RefreshSong();
        StartSongTimer();
        UpdatePollingForVisibility();
    }

    private void OnUnloaded(object sender, RoutedEventArgs e)
    {
        _config.Changed -= OnConfigChanged;
        _engine.StatusChanged -= OnEngineStatusChanged;
        StopSongTimer();
        _pollTimer.Stop();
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
            UpdatePollingForVisibility();
        }
        else
        {
            StopSongTimer();
            _pollTimer.Stop();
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
            SyncOffsetSlider.Value = _config.Current.Lyrics.SyncOffsetSeconds;
            FollowAnyPlayerCheck.IsChecked = _config.Current.System.FollowAnyPlayer;
        }
        finally
        {
            _loading = false;
        }

        UpdateSyncOffsetLabel();
    }

    private async void OnScanClick(object sender, RoutedEventArgs e)
    {
        if (_disposed || _scanning)
        {
            return;
        }

        _scanning = true;
        ScanButton.IsEnabled = false;
        var generation = ++_scanGeneration;
        _expiredAutoRefreshCount = 0;

        // Detach the session but keep an in-flight poll alive: cancelling it
        // could abort a confirmation that is already on the wire and lose the
        // login cookies. The poll's result is routed through the global login
        // check, and a stale session result is ignored.
        _session = null;
        _pollTimer.Stop();
        SetLoginStatus("正在获取二维码…", MutedBrush);

        try
        {
            using var linked = CancellationTokenSource.CreateLinkedTokenSource(_lifetime.Token);
            var session = await _netease.CreateQrLoginAsync(linked.Token);
            if (_disposed)
            {
                return;
            }

            // A confirmation may have arrived while this request was in flight
            // (for example the user refreshed right before the phone confirmed).
            // The login is global, so reflect it instead of showing another QR.
            if (_netease.IsLoggedIn)
            {
                ApplyLoggedInState();
                return;
            }

            if (generation != _scanGeneration || !IsVisible)
            {
                return;
            }

            if (session is null)
            {
                _session = null;
                ClearQrCode();
                ScanButton.Content = "扫码登录";
                SetLoginStatus("二维码获取失败，请检查网络后重试", ErrorBrush);
                return;
            }

            _session = session;
            ShowQrCode(session);
            BeginPolling();
            SetLoginStatus("等待扫码…", MutedBrush);
        }
        catch (OperationCanceledException) when (_disposed)
        {
            // The tab was disposed while the request was in flight.
        }
        catch (Exception ex)
        {
            AppLog.Error("QR login request failed.", ex);
            if (!_disposed)
            {
                _session = null;
                ClearQrCode();
                ScanButton.Content = "扫码登录";
                SetLoginStatus("二维码获取失败，请检查网络后重试", ErrorBrush);
            }
        }
        finally
        {
            _scanning = false;
            if (!_disposed)
            {
                ScanButton.IsEnabled = !_netease.IsLoggedIn;
            }
        }
    }

    private async void OnPollTick(object? sender, EventArgs e)
    {
        var session = _session;
        var cancellation = _pollCancellation;
        if (_disposed || _polling || session is null || cancellation is null)
        {
            return;
        }

        _polling = true;
        try
        {
            var status = await _netease.PollQrLoginAsync(session, cancellation.Token);
            if (_disposed)
            {
                return;
            }

            // Login success is global: honour it even when the session was
            // replaced by a refresh while this poll was in flight.
            if (status.State == QrLoginState.Confirmed || _netease.IsLoggedIn)
            {
                ApplyLoggedInState();
                return;
            }

            if (!ReferenceEquals(_session, session))
            {
                return;
            }

            switch (status.State)
            {
                case QrLoginState.Waiting:
                    SetLoginStatus("等待扫码…", MutedBrush);
                    break;
                case QrLoginState.Scanned:
                    _expiredAutoRefreshCount = 0;
                    SetLoginStatus("已扫码，请在手机上确认登录", MutedBrush);
                    break;
                case QrLoginState.Expired:
                    await HandleExpiredAsync();
                    break;
                default:
                    _session = null;
                    StopPolling();
                    ClearQrCode();
                    ScanButton.Content = "扫码登录";
                    SetLoginStatus(status.Message ?? "登录失败，请重试", ErrorBrush);
                    QrHintText.Text = "登录失败，请点击“扫码登录”重试。";
                    break;
            }
        }
        catch (OperationCanceledException)
        {
            // A new QR request, logout or tab disposal cancelled this poll.
        }
        catch (Exception ex)
        {
            AppLog.Error("QR login poll failed.", ex);
            if (!_disposed && ReferenceEquals(_session, session))
            {
                StopPolling();
                SetLoginStatus("网络异常，已停止轮询，请重新获取二维码", ErrorBrush);
            }
        }
        finally
        {
            _polling = false;
        }
    }

    private void ApplyLoggedInState()
    {
        _expiredAutoRefreshCount = 0;
        _scanGeneration++;
        CancelSession();
        ClearQrCode();
        RefreshLoginControls();
        SetLoginStatus("已登录", SuccessBrush);
        QrHintText.Text = "已登录，歌词将使用账号权限获取。";
    }

    private async Task HandleExpiredAsync()
    {
        if (_expiredAutoRefreshCount >= MaxExpiredAutoRefresh)
        {
            _session = null;
            StopPolling();
            ClearQrCode();
            ScanButton.Content = "扫码登录";
            ScanButton.IsEnabled = true;
            SetLoginStatus("二维码多次过期，请手动刷新", ErrorBrush);
            QrHintText.Text = "二维码多次过期，请点击“扫码登录”手动刷新。";
            return;
        }

        _expiredAutoRefreshCount++;
        var generation = _scanGeneration;
        _session = null;
        StopPolling();
        ClearQrCode();
        ScanButton.IsEnabled = false;
        SetLoginStatus("二维码已过期，正在自动刷新…", MutedBrush);
        QrHintText.Text = "二维码已过期，正在自动获取新的二维码…";

        try
        {
            using var linked = CancellationTokenSource.CreateLinkedTokenSource(_lifetime.Token);
            var session = await _netease.CreateQrLoginAsync(linked.Token);
            if (_disposed)
            {
                return;
            }

            if (_netease.IsLoggedIn)
            {
                ApplyLoggedInState();
                return;
            }

            if (generation != _scanGeneration)
            {
                return;
            }

            if (session is null)
            {
                ClearQrCode();
                ScanButton.Content = "扫码登录";
                SetLoginStatus("自动刷新二维码失败，请手动刷新", ErrorBrush);
                QrHintText.Text = "自动刷新失败，请点击“扫码登录”重试。";
                return;
            }

            _session = session;
            ShowQrCode(session);
            BeginPolling();
            SetLoginStatus("等待扫码…", MutedBrush);
        }
        catch (OperationCanceledException) when (_disposed)
        {
            // The tab was disposed while the refresh was in flight.
        }
        catch (Exception ex)
        {
            AppLog.Error("QR auto refresh failed.", ex);
            if (!_disposed)
            {
                ClearQrCode();
                ScanButton.Content = "扫码登录";
                SetLoginStatus("自动刷新二维码失败，请手动刷新", ErrorBrush);
                QrHintText.Text = "自动刷新失败，请点击“扫码登录”重试。";
            }
        }
        finally
        {
            if (!_disposed)
            {
                ScanButton.IsEnabled = !_netease.IsLoggedIn && !_scanning;
            }
        }
    }

    private async void OnLogoutClick(object sender, RoutedEventArgs e)
    {
        if (_disposed)
        {
            return;
        }

        LogoutButton.IsEnabled = false;
        try
        {
            await _netease.LogoutAsync();
        }
        catch (Exception ex)
        {
            AppLog.Error("Logout failed.", ex);
        }
        finally
        {
            if (!_disposed)
            {
                _scanGeneration++;
                CancelSession();
                ClearQrCode();
                RefreshLoginControls();
                SetLoginStatus("未登录", MutedBrush);
                QrHintText.Text = DefaultQrHint;
            }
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

    private void OnSyncOffsetChanged(object sender, RoutedPropertyChangedEventArgs<double> e)
    {
        UpdateSyncOffsetLabel();
        if (_loading || _applying)
        {
            return;
        }

        var offset = Math.Round(SyncOffsetSlider.Value, 1);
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

    private void OnFollowAnyPlayerChanged(object sender, RoutedEventArgs e)
    {
        if (_loading || _applying)
        {
            return;
        }

        var followAnyPlayer = FollowAnyPlayerCheck.IsChecked == true;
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

    private void RefreshLoginControls()
    {
        var loggedIn = _netease.IsLoggedIn;
        ScanButton.IsEnabled = !loggedIn && !_scanning;
        LogoutButton.IsEnabled = loggedIn;

        if (loggedIn)
        {
            LoginStatusText.Text = "已登录";
            LoginStatusText.Foreground = SuccessBrush;
            CancelSession();
            ClearQrCode();
            ScanButton.Content = "扫码登录";
            return;
        }

        LoginStatusText.Foreground = MutedBrush;
        if (_session is not null)
        {
            // A QR session is still pending; keep its current poll status text.
            ScanButton.Content = "刷新二维码";
            return;
        }

        LoginStatusText.Text = "未登录";
        ScanButton.Content = "扫码登录";
        ClearQrCode();
    }

    private void ShowQrCode(QrLoginSession session)
    {
        QrImage.Source = CreateQrBitmap(session.QrContent);
        QrImage.Visibility = Visibility.Visible;
        QrPlaceholder.Visibility = Visibility.Collapsed;
        ScanButton.Content = "刷新二维码";
        QrHintText.Text = "请使用网易云音乐 App 扫一扫登录，二维码会定期检查状态。";
    }

    private void ClearQrCode()
    {
        QrImage.Source = null;
        QrImage.Visibility = Visibility.Collapsed;
        QrPlaceholder.Visibility = Visibility.Visible;
    }

    private void BeginPolling()
    {
        _pollCancellation ??= CancellationTokenSource.CreateLinkedTokenSource(_lifetime.Token);
        UpdatePollingForVisibility();
    }

    private void StopPolling()
    {
        _pollTimer.Stop();
        var cancellation = _pollCancellation;
        _pollCancellation = null;
        cancellation?.Cancel();
        cancellation?.Dispose();
    }

    private void CancelSession()
    {
        _session = null;
        StopPolling();
    }

    private void UpdatePollingForVisibility()
    {
        if (_disposed)
        {
            return;
        }

        var shouldPoll = IsLoaded
            && IsVisible
            && _session is not null
            && !_netease.IsLoggedIn
            && _pollCancellation is not null;

        if (shouldPoll)
        {
            if (!_pollTimer.IsEnabled)
            {
                _pollTimer.Start();
            }
        }
        else
        {
            _pollTimer.Stop();
        }
    }

    private void StartSongTimer()
    {
        if (!_disposed && !_songTimer.IsEnabled)
        {
            _songTimer.Start();
        }
    }

    private void StopSongTimer() => _songTimer.Stop();

    private void SetLoginStatus(string text, Brush brush)
    {
        if (_disposed)
        {
            return;
        }

        LoginStatusText.Text = text;
        LoginStatusText.Foreground = brush;
    }

    private void UpdateSyncOffsetLabel() =>
        SyncOffsetValue.Text = $"{SyncOffsetSlider.Value:+0.0;-0.0;0.0} 秒";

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

    private static BitmapImage CreateQrBitmap(string content)
    {
        using var generator = new QRCodeGenerator();
        using var data = generator.CreateQrCode(content, QRCodeGenerator.ECCLevel.Q);
        var png = new PngByteQRCode(data).GetGraphic(10);

        var image = new BitmapImage();
        using var stream = new MemoryStream(png);
        image.BeginInit();
        image.CacheOption = BitmapCacheOption.OnLoad;
        image.StreamSource = stream;
        image.EndInit();
        image.Freeze();
        return image;
    }
}
