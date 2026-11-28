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
    private PreviewRunner? _preview;
    private ConfigService? _config;
    private MonitorService? _monitors;
    private GlyphBitmapCache? _cache;
    private OverlayManager? _overlay;
    private FullscreenService? _fullscreen;
    private NeteaseClient? _netease;
    private LyricEngine? _engine;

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

        AppPaths.EnsureCreated();
        _config = new ConfigService(new ConfigStore(AppPaths.ConfigFile));
        var credentials = new DpapiCredentialStore(AppPaths.AuthFile);
        var lyricCache = new LyricCacheStore(AppPaths.LyricsDirectory);
        var matchCache = new SongMatchCacheStore(AppPaths.SongMatchCacheFile);
        _netease = new NeteaseClient(credentials, lyricCache: lyricCache);
        _monitors = new MonitorService();
        _cache = new GlyphBitmapCache();
        _overlay = new OverlayManager(_monitors, _cache, _config);

        var watcher = new SmtcPlaybackWatcher(_config.Current.System.FollowAnyPlayer);
        _engine = new LyricEngine(
            watcher,
            _netease,
            new LyricScheduler(),
            _overlay,
            _config,
            lyricCache,
            matchCache);

        _fullscreen = new FullscreenService();
        _fullscreen.FullscreenChanged += OnFullscreenChanged;
        _fullscreen.Start();

        _engine.Start();
    }

    protected override void OnExit(ExitEventArgs e)
    {
        DispatcherUnhandledException -= OnDispatcherUnhandledException;

        if (_fullscreen is not null)
        {
            _fullscreen.FullscreenChanged -= OnFullscreenChanged;
            _fullscreen.Dispose();
        }

        _engine?.Dispose();
        _overlay?.Dispose();
        _monitors?.Dispose();
        _netease?.Dispose();
        _config?.Dispose();
        _preview?.Dispose();
        base.OnExit(e);
    }

    private void OnFullscreenChanged(bool isFullscreen)
    {
        var hide = isFullscreen && (_config?.Current.System.HideOnFullscreen ?? true);
        _overlay?.SetFullscreenHidden(hide);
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
}
