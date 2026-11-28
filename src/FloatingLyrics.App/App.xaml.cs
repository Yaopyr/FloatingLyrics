using System.Windows;
using System.Windows.Threading;
using FloatingLyrics.App.Configuration;
using FloatingLyrics.App.Engine;
using FloatingLyrics.App.Infrastructure;
using FloatingLyrics.App.Overlay;
using FloatingLyrics.App.Playback;
using FloatingLyrics.App.Preview;
using FloatingLyrics.Core.Config;
using FloatingLyrics.Core.Lyrics;
using FloatingLyrics.Core.Netease;

namespace FloatingLyrics.App;

/// <summary>
/// Interaction logic for App.xaml
/// </summary>
public partial class App : System.Windows.Application
{
    private const string SingleInstanceName = "FloatingLyrics.SingleInstance";

    private PreviewRunner? _preview;
    private ConfigService? _config;
    private MonitorService? _monitors;
    private GlyphBitmapCache? _cache;
    private OverlayManager? _overlay;
    private FullscreenService? _fullscreen;
    private NeteaseClient? _netease;
    private SmtcPlaybackWatcher? _watcher;
    private LyricEngine? _engine;
    private TrayIcon? _tray;
    private HotkeyManager? _hotkeys;
    private SingleInstance? _singleInstance;
    private bool _exitRequested;
    private bool _exiting;

    protected override void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);
        ShutdownMode = ShutdownMode.OnExplicitShutdown;
        DispatcherUnhandledException += OnDispatcherUnhandledException;

        if (e.Args.Any(argument => string.Equals(argument, "--preview", StringComparison.OrdinalIgnoreCase)))
        {
            _preview = new PreviewRunner();
            _preview.Start();
            return;
        }

        _singleInstance = new SingleInstance(SingleInstanceName);
        if (!_singleInstance.IsFirstInstance)
        {
            AppLog.Info("Another instance is already running; exiting.");
            _singleInstance.Dispose();
            _singleInstance = null;
            Shutdown();
            return;
        }

        _singleInstance.SecondInstanceStarted += OnSecondInstanceStarted;
        AppLog.Info("FloatingLyrics starting.");

        AppPaths.EnsureCreated();
        _config = new ConfigService(new ConfigStore(AppPaths.ConfigFile));
        var credentials = new DpapiCredentialStore(AppPaths.AuthFile);
        var lyricCache = new LyricCacheStore(AppPaths.LyricsDirectory);
        var matchCache = new SongMatchCacheStore(AppPaths.SongMatchCacheFile);
        _netease = new NeteaseClient(credentials, lyricCache: lyricCache);
        _monitors = new MonitorService();
        _cache = new GlyphBitmapCache();
        _overlay = new OverlayManager(_monitors, _cache, _config);

        _watcher = new SmtcPlaybackWatcher(_config.Current.System.FollowAnyPlayer);
        _engine = new LyricEngine(
            _watcher,
            _netease,
            new LyricScheduler(),
            _overlay,
            _config,
            lyricCache,
            matchCache);

        _fullscreen = new FullscreenService();
        _fullscreen.FullscreenChanged += OnFullscreenChanged;
        _fullscreen.Start();

        _tray = new TrayIcon(_config, _engine, _overlay, OpenSettings, RequestExit);
        AppLog.Info("Tray icon created.");
        _hotkeys = new HotkeyManager();
        _hotkeys.ToggleRequested += OnToggleHotkey;
        _hotkeys.PauseRequested += OnPauseHotkey;
        _hotkeys.SettingsRequested += OnSettingsHotkey;
        _config.Changed += OnConfigChanged;
        ApplyHotkeys(_config.Current.System);

        _engine.Start();
    }

    protected override void OnExit(ExitEventArgs e)
    {
        if (_exiting)
        {
            base.OnExit(e);
            return;
        }

        _exiting = true;
        DispatcherUnhandledException -= OnDispatcherUnhandledException;

        if (_config is not null)
        {
            _config.Changed -= OnConfigChanged;
        }

        if (_hotkeys is not null)
        {
            _hotkeys.ToggleRequested -= OnToggleHotkey;
            _hotkeys.PauseRequested -= OnPauseHotkey;
            _hotkeys.SettingsRequested -= OnSettingsHotkey;
            _hotkeys.Dispose();
            _hotkeys = null;
        }

        _tray?.Dispose();
        _tray = null;

        if (_fullscreen is not null)
        {
            _fullscreen.FullscreenChanged -= OnFullscreenChanged;
            _fullscreen.Dispose();
            _fullscreen = null;
        }

        _engine?.Dispose();
        _overlay?.Dispose();
        _monitors?.Dispose();
        _netease?.Dispose();
        _config?.Dispose();
        _preview?.Dispose();

        if (_singleInstance is not null)
        {
            _singleInstance.SecondInstanceStarted -= OnSecondInstanceStarted;
            _singleInstance.Dispose();
            _singleInstance = null;
        }

        AppLog.Info("FloatingLyrics stopped.");
        base.OnExit(e);
    }

    private void OnFullscreenChanged(bool isFullscreen)
    {
        var hide = isFullscreen && (_config?.Current.System.HideOnFullscreen ?? true);
        _overlay?.SetFullscreenHidden(hide);
    }

    private void OnSecondInstanceStarted()
    {
        AppLog.Info("Second instance detected; opening settings.");
        Dispatch(OpenSettings);
    }

    private void OnConfigChanged(AppConfig config)
    {
        if (_watcher is not null)
        {
            _watcher.FollowAnyPlayer = config.System.FollowAnyPlayer;
        }

        ApplyHotkeys(config.System);
    }

    private void ApplyHotkeys(SystemConfig system)
    {
        if (_hotkeys is null)
        {
            return;
        }

        if (_hotkeys.TryRegister(
                system.ToggleHotkey,
                system.PauseHotkey,
                system.SettingsHotkey,
                out var error))
        {
            AppLog.Info(
                $"Global hotkeys registered: {system.ToggleHotkey}, {system.PauseHotkey}, {system.SettingsHotkey}.");
            return;
        }

        AppLog.Warn($"Global hotkeys could not be registered: {error}");
        _tray?.ShowWarning(error ?? "全局热键注册失败。");
    }

    private void OnToggleHotkey()
    {
        Dispatch(() =>
        {
            if (_overlay is null)
            {
                return;
            }

            var visible = !_overlay.IsUserVisible;
            _overlay.SetUserVisible(visible);
            AppLog.Info($"Lyrics visibility toggled by hotkey: {visible}.");
        });
    }

    private void OnPauseHotkey()
    {
        Dispatch(() =>
        {
            if (_engine is null)
            {
                return;
            }

            _engine.TogglePause();
            AppLog.Info($"Lyrics pause toggled by hotkey: {_engine.IsPaused}.");
        });
    }

    private void OnSettingsHotkey() => Dispatch(OpenSettings);

    private void OpenSettings()
    {
        AppLog.Info("Settings requested.");
        System.Windows.MessageBox.Show(
            "设置界面将在下一任务提供",
            "FloatingLyrics",
            MessageBoxButton.OK,
            MessageBoxImage.Information);
    }

    private void RequestExit()
    {
        Dispatch(() =>
        {
            if (_exitRequested)
            {
                return;
            }

            _exitRequested = true;
            AppLog.Info("Exit requested.");
            Shutdown();
        });
    }

    private void OnDispatcherUnhandledException(object sender, DispatcherUnhandledExceptionEventArgs e)
    {
        AppLog.Error("Unhandled UI exception.", e.Exception);
        System.Windows.MessageBox.Show(
            e.Exception.Message,
            "FloatingLyrics",
            System.Windows.MessageBoxButton.OK,
            System.Windows.MessageBoxImage.Error);
        e.Handled = true;
    }

    private void Dispatch(Action action)
    {
        if (Dispatcher.HasShutdownStarted || Dispatcher.HasShutdownFinished)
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
