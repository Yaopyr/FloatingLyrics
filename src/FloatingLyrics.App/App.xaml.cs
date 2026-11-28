using System.Windows;
using FloatingLyrics.App.Configuration;
using FloatingLyrics.App.Infrastructure;
using FloatingLyrics.App.Overlay;
using FloatingLyrics.App.Preview;
using FloatingLyrics.Core.Config;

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

    protected override void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);
        ShutdownMode = ShutdownMode.OnExplicitShutdown;

        if (e.Args.Any(argument => string.Equals(argument, "--preview", StringComparison.OrdinalIgnoreCase)))
        {
            _preview = new PreviewRunner();
            _preview.Start();
            return;
        }

        AppPaths.EnsureCreated();
        _config = new ConfigService(new ConfigStore(AppPaths.ConfigFile));
        _monitors = new MonitorService();
        _cache = new GlyphBitmapCache();
        _overlay = new OverlayManager(_monitors, _cache, _config);

        _fullscreen = new FullscreenService();
        _fullscreen.FullscreenChanged += OnFullscreenChanged;
        _fullscreen.Start();
    }

    protected override void OnExit(ExitEventArgs e)
    {
        if (_fullscreen is not null)
        {
            _fullscreen.FullscreenChanged -= OnFullscreenChanged;
            _fullscreen.Dispose();
        }

        _overlay?.Dispose();
        _monitors?.Dispose();
        _config?.Dispose();
        _preview?.Dispose();
        base.OnExit(e);
    }

    private void OnFullscreenChanged(bool isFullscreen)
    {
        var hide = isFullscreen && (_config?.Current.System.HideOnFullscreen ?? true);
        _overlay?.SetFullscreenHidden(hide);
    }
}
