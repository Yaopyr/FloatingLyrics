using System.Diagnostics;
using System.Reflection;
using System.Windows;
using System.Windows.Media.Animation;
using System.Windows.Threading;
using FloatingLyrics.App.Configuration;
using FloatingLyrics.App.Engine;
using FloatingLyrics.App.Infrastructure;
using FloatingLyrics.App.Overlay;
using FloatingLyrics.App.Overlay.Rendering;
using FloatingLyrics.App.Playback;
using FloatingLyrics.App.Preview;
using FloatingLyrics.App.Settings;
using FloatingLyrics.App.Taskbar;
using FloatingLyrics.Core.Config;
using FloatingLyrics.Core.Materials;
using FloatingLyrics.Core.Lyrics;
using FloatingLyrics.Core.Lyrics.Arbitration;
using FloatingLyrics.Core.Lyrics.Providers.Kugou;
using FloatingLyrics.Core.Lyrics.Providers.Local;
using FloatingLyrics.Core.Lyrics.Providers.Lrclib;
using FloatingLyrics.Core.Lyrics.Providers.Netease;
using FloatingLyrics.Core.Lyrics.Providers.Qq;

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
    private MaterialCapabilityService? _materialCapabilities;
    private FullscreenService? _fullscreen;
    private IReadOnlyList<ILyricsProvider>? _providers;
    private SmtcSessionHub? _sessionHub;
    private SmtcPlaybackView? _watcher;
    private LyricEngine? _engine;
    private AppMenu? _appMenu;
    private TrayIcon? _tray;
    private TaskbarWidgetController? _taskbarWidget;
    private UpdateService? _updates;
    private HotkeyManager? _hotkeys;
    private SettingsWindow? _settingsWindow;
    private (string Toggle, string Pause, string Settings)? _appliedHotkeys;
    private SingleInstance? _singleInstance;
    private AppLogTraceListener? _traceListener;
    private readonly DispatcherTimer _styleRefreshTimer = new(DispatcherPriority.Background)
    {
        Interval = TimeSpan.FromMilliseconds(150),
    };
    private bool _exitRequested;
    private bool _exiting;

    protected override void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);
        ShutdownMode = ShutdownMode.OnExplicitShutdown;

        // WPF otherwise ticks storyboards at the monitor refresh rate. Cap
        // every timeline (and its children) at 60 FPS so high-refresh displays
        // do not render animations more often than the app needs.
        try
        {
            Timeline.DesiredFrameRateProperty.OverrideMetadata(
                typeof(Timeline),
                new FrameworkPropertyMetadata((int?)60));
        }
        catch (InvalidOperationException)
        {
            // Timelines were already created and the metadata is sealed.
            AppLog.Warn("Animation frame cap could not be applied.");
        }

        RegisterExceptionHandlers();
        _styleRefreshTimer.Tick += OnStyleRefreshTick;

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
        _singleInstance.StartListening();
        AppLog.Info("FloatingLyrics starting.");

        AppPaths.EnsureCreated();
        InstallTraceBridge();
        _config = new ConfigService(new ConfigStore(AppPaths.ConfigFile));
        var lyricCache = new LyricCacheStore(AppPaths.LyricsDirectory);
        var registeredProviders = new List<ILyricsProvider>
        {
            new LocalLyricsProvider(AppPaths.LocalLyricsDirectory),
            new NeteaseLyricsProvider(lyricCache, AppPaths.SongMatchCacheFile),
            new KugouLyricsProvider(lyricCache),
            new QqLyricsProvider(),
            new LrclibLyricsProvider(lyricCache),
        };
        _providers = LyricsProviderFactory.Select(registeredProviders, _config.Current.Lyrics.Providers);
        var resolver = new LyricsResolver(_providers);
        _monitors = new MonitorService();
        _cache = new GlyphBitmapCache();
        _materialCapabilities = new MaterialCapabilityService();
        _overlay = new OverlayManager(_monitors, _cache, _config, materialCapabilities: _materialCapabilities);

        _sessionHub = new SmtcSessionHub(_config.Current.System.NeteaseMemoryClock);
        _sessionHub.ThirtyTwoBitDetected += OnThirtyTwoBitDetected;
        _watcher = _sessionHub.CreateView(_config.Current.System.FollowAnyPlayer);
        _engine = new LyricEngine(
            _watcher,
            resolver,
            new LyricScheduler(),
            _overlay,
            _config);

        _fullscreen = new FullscreenService();
        _fullscreen.FullscreenChanged += OnFullscreenChanged;
        _fullscreen.Start();

        // Created before the menu so an early manual check never sees null.
        _updates = new UpdateService(
            GetAppVersion(),
            AppPaths.UpdateStateFile,
            OnUpdateAvailable);

        _appMenu = new AppMenu(
            _engine,
            _overlay,
            _config,
            OpenSettings,
            RequestExit,
            () => _ = CheckForUpdatesFromMenuAsync());
        _tray = new TrayIcon(_engine, _appMenu, OpenSettings);
        AppLog.Info("Tray icon created.");

        // The widget must always mirror the NetEase session, even when the
        // lyrics engine follows any player, so it gets its own view on the
        // shared SMTC session hub.
        var widgetView = _sessionHub.CreateView(followAnyPlayer: false);
        _taskbarWidget = new TaskbarWidgetController(widgetView, widgetView, _appMenu);
        _taskbarWidget.Start();
        _taskbarWidget.SetFullscreenHidden(_fullscreen.IsFullscreen);
        _taskbarWidget.SetEnabled(_config.Current.System.ShowTaskbarWidget);
        _hotkeys = new HotkeyManager();
        _hotkeys.ToggleRequested += OnToggleHotkey;
        _hotkeys.PauseRequested += OnPauseHotkey;
        _hotkeys.SettingsRequested += OnSettingsHotkey;
        _config.Changed += OnConfigChanged;
        ApplyHotkeys(_config.Current.System);

        _engine.Start();

        _ = CheckForUpdatesAsync();
    }

    private static string GetAppVersion()
    {
        var assembly = typeof(App).Assembly;
        var informational = assembly
            .GetCustomAttribute<AssemblyInformationalVersionAttribute>()
            ?.InformationalVersion;
        if (!string.IsNullOrWhiteSpace(informational))
        {
            return informational;
        }

        return assembly.GetName().Version?.ToString(3) ?? "1.0.0";
    }

    private void OnUpdateAvailable(UpdateInfo info)
    {
        if (Dispatcher.HasShutdownStarted || Dispatcher.HasShutdownFinished)
        {
            return;
        }

        Dispatcher.BeginInvoke(
            DispatcherPriority.Background,
            () => _tray?.ShowUpdate(info.Tag, info.ReleaseUrl));
    }

    private Task<UpdateCheckResult> CheckForUpdatesAsync(bool manual = false) =>
        _updates is null
            ? Task.FromResult(new UpdateCheckResult(UpdateCheckStatus.Busy, null, null))
            : _updates.CheckAsync(manual);

    private async Task CheckForUpdatesFromMenuAsync()
    {
        var result = await CheckForUpdatesAsync(manual: true);
        Dispatch(() =>
        {
            switch (result.Status)
            {
                case UpdateCheckStatus.UpdateAvailable when result.Update is not null:
                    _tray?.ShowUpdate(result.Update.Tag, result.Update.ReleaseUrl);
                    break;
                case UpdateCheckStatus.UpToDate:
                    _tray?.ShowInfo("已是最新版本。");
                    break;
                case UpdateCheckStatus.Failed:
                    _tray?.ShowWarning(result.ErrorMessage ?? "检查更新失败，请稍后重试。");
                    break;
            }
        });
    }

    protected override void OnExit(ExitEventArgs e)
    {
        if (_exiting)
        {
            base.OnExit(e);
            return;
        }

        _exiting = true;
        UnregisterExceptionHandlers();

        try
        {
            _styleRefreshTimer.Stop();
            _styleRefreshTimer.Tick -= OnStyleRefreshTick;

            if (_config is not null)
            {
                _config.Changed -= OnConfigChanged;
            }

            if (_hotkeys is not null)
            {
                _hotkeys.ToggleRequested -= OnToggleHotkey;
                _hotkeys.PauseRequested -= OnPauseHotkey;
                _hotkeys.SettingsRequested -= OnSettingsHotkey;
                TryDispose("hotkeys", _hotkeys);
                _hotkeys = null;
            }

            TryDispose("taskbar widget", _taskbarWidget);
            _taskbarWidget = null;
            TryDispose("update service", _updates);
            _updates = null;
            TryDispose("tray icon", _tray);
            _tray = null;
            _appMenu = null;

            if (_fullscreen is not null)
            {
                _fullscreen.FullscreenChanged -= OnFullscreenChanged;
                TryDispose("fullscreen service", _fullscreen);
                _fullscreen = null;
            }

            TryDispose("settings window", _settingsWindow);
            _settingsWindow = null;

            TryDispose("lyric engine", _engine);
            _engine = null;
            TryDisposeAsync("session hub", _sessionHub);
            _sessionHub = null;
            TryDispose("overlay manager", _overlay);
            _overlay = null;
            TryDispose("material capabilities", _materialCapabilities);
            _materialCapabilities = null;
            TryDispose("monitor service", _monitors);
            _monitors = null;
            if (_providers is not null)
            {
                foreach (var provider in _providers)
                {
                    if (provider is IDisposable disposable)
                    {
                        TryDispose($"lyrics provider '{provider.Id}'", disposable);
                    }
                }

                _providers = null;
            }

            TryDispose("configuration service", _config);
            _config = null;
            TryDispose("preview runner", _preview);
            _preview = null;

            if (_singleInstance is not null)
            {
                _singleInstance.SecondInstanceStarted -= OnSecondInstanceStarted;
                TryDispose("single instance", _singleInstance);
                _singleInstance = null;
            }

            AppLog.Info("FloatingLyrics stopped.");
        }
        finally
        {
            RemoveTraceBridge();
            base.OnExit(e);
        }
    }

    private void RegisterExceptionHandlers()
    {
        DispatcherUnhandledException += OnDispatcherUnhandledException;
        AppDomain.CurrentDomain.UnhandledException += OnAppDomainUnhandledException;
        TaskScheduler.UnobservedTaskException += OnUnobservedTaskException;
    }

    private void UnregisterExceptionHandlers()
    {
        DispatcherUnhandledException -= OnDispatcherUnhandledException;
        AppDomain.CurrentDomain.UnhandledException -= OnAppDomainUnhandledException;
        TaskScheduler.UnobservedTaskException -= OnUnobservedTaskException;
    }

    private void InstallTraceBridge()
    {
        if (_traceListener is not null)
        {
            return;
        }

        _traceListener = new AppLogTraceListener();
        Trace.Listeners.Add(_traceListener);
        AppLog.Info("Trace logging bridge installed.");
    }

    private void RemoveTraceBridge()
    {
        if (_traceListener is null)
        {
            return;
        }

        Trace.Listeners.Remove(_traceListener);
        _traceListener.Dispose();
        _traceListener = null;
    }

    private static void TryDispose(string name, IDisposable? disposable)
    {
        if (disposable is null)
        {
            return;
        }

        try
        {
            disposable.Dispose();
        }
        catch (Exception ex)
        {
            // One faulty cleanup must not skip the remaining disposals.
            AppLog.Error($"Cleanup failed: {name}.", ex);
        }
    }

    private static void TryDisposeAsync(string name, IAsyncDisposable? disposable)
    {
        if (disposable is null)
        {
            return;
        }

        try
        {
            disposable.DisposeAsync().AsTask().GetAwaiter().GetResult();
        }
        catch (Exception ex)
        {
            // One faulty cleanup must not skip the remaining disposals.
            AppLog.Error($"Cleanup failed: {name}.", ex);
        }
    }

    private void OnFullscreenChanged(bool isFullscreen)
    {
        // The taskbar widget still hides in fullscreen (the taskbar itself is
        // not visible there); the lyric overlay stays visible and re-asserts
        // its topmost position instead.
        _taskbarWidget?.SetFullscreenHidden(isFullscreen);
        _overlay?.SetFullscreenActive(isFullscreen);
    }

    private void OnSecondInstanceStarted()
    {
        AppLog.Info("Second instance detected; opening settings.");
        Dispatch(OpenSettings);
    }

    private void OnThirtyTwoBitDetected()
    {
        Dispatch(() => _tray?.ShowWarning(
            "检测到 32 位网易云客户端，未读取其进程内存；请使用 64 位客户端以获取播放进度。"));
    }

    private void OnConfigChanged(AppConfig config)
    {
        if (_watcher is not null)
        {
            _watcher.FollowAnyPlayer = config.System.FollowAnyPlayer;
        }

        _sessionHub?.SetMemoryClockEnabled(config.System.NeteaseMemoryClock);

        ApplyHotkeys(config.System);
        _taskbarWidget?.SetEnabled(config.System.ShowTaskbarWidget);

        // Restyle already-visible lines for every config source, including
        // manual edits of config.json while the settings window is closed.
        // Coalesce bursts (slider drags, watcher reloads) into one rebuild.
        _styleRefreshTimer.Stop();
        _styleRefreshTimer.Start();
    }

    private void OnStyleRefreshTick(object? sender, EventArgs e)
    {
        _styleRefreshTimer.Stop();

        // Environment capabilities (for example transparency effects) can change
        // while the app runs; re-check them before rebuilding the visible lines.
        var appearance = _config?.Current.Appearance;
        _materialCapabilities?.Refresh(appearance is not null && MaterialCapabilityService.IsMaterialActive(appearance));
        _overlay?.RefreshStyle();
    }

    private void ApplyHotkeys(SystemConfig system)
    {
        if (_hotkeys is null)
        {
            return;
        }

        var combination = (system.ToggleHotkey, system.PauseHotkey, system.SettingsHotkey);
        if (_appliedHotkeys == combination)
        {
            return;
        }

        var result = _hotkeys.TryRegister(
            system.ToggleHotkey,
            system.PauseHotkey,
            system.SettingsHotkey);
        _appliedHotkeys = combination;

        var registered = new List<string>(3);
        if (result.ToggleRegistered)
        {
            registered.Add($"显示/隐藏={result.ToggleCombination}");
        }

        if (result.PauseRegistered)
        {
            registered.Add($"暂停/恢复={result.PauseCombination}");
        }

        if (result.SettingsRegistered)
        {
            registered.Add($"打开设置={result.SettingsCombination}");
        }

        if (registered.Count > 0)
        {
            AppLog.Info($"Global hotkeys registered: {string.Join(", ", registered)}.");
        }

        if (result.AllSucceeded)
        {
            return;
        }

        var details = string.Join(
            "；",
            result.Failures.Select(failure =>
                $"{failure.Action}“{failure.Combination}”：{failure.Message}"));
        AppLog.Warn($"Global hotkeys partially unavailable: {details}");
        _tray?.ShowWarning($"部分全局热键不可用：{details}");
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
        if (_config is null
            || _overlay is null
            || _monitors is null
            || _engine is null
            || _hotkeys is null)
        {
            return;
        }

        if (_settingsWindow is null)
        {
            var window = new SettingsWindow(
                _config,
                _overlay,
                _monitors,
                _engine,
                _hotkeys,
                () => CheckForUpdatesAsync(manual: true),
                _materialCapabilities);
            window.Closed += OnSettingsWindowClosed;
            _settingsWindow = window;
            AppLog.Info("Settings window created.");
        }

        _settingsWindow.ShowOrActivate();
    }

    /// <summary>
    /// The settings window is destroyed on close, so the next request builds a
    /// fresh instance instead of reusing a hidden one.
    /// </summary>
    private void OnSettingsWindowClosed(object? sender, EventArgs e)
    {
        if (sender is SettingsWindow window)
        {
            window.Closed -= OnSettingsWindowClosed;
        }

        _settingsWindow = null;
        AppLog.Info("Settings window closed.");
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
        ReportUnhandledException("Unhandled UI exception.", e.Exception);
        e.Handled = true;
    }

    private void OnAppDomainUnhandledException(object sender, UnhandledExceptionEventArgs e)
    {
        // The runtime is terminating the process; the log write is the only
        // reliable action left, but try the balloon for a visible hint too.
        ReportUnhandledException("Unhandled AppDomain exception.", e.ExceptionObject as Exception);
    }

    private void OnUnobservedTaskException(object? sender, UnobservedTaskExceptionEventArgs e)
    {
        e.SetObserved();
        ReportUnhandledException("Unobserved task exception.", e.Exception);
    }

    private void ReportUnhandledException(string context, Exception? exception)
    {
        AppLog.Error(context, exception);

        if (_tray is null)
        {
            return;
        }

        try
        {
            _tray.ShowWarning("发生未处理异常，已记录到日志");
        }
        catch (Exception ex)
        {
            AppLog.Error("Failed to show the unhandled-exception balloon.", ex);
        }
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
