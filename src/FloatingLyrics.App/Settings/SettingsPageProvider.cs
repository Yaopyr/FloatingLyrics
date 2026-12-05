using System.Windows.Controls;
using FloatingLyrics.App.Configuration;
using FloatingLyrics.App.Engine;
using FloatingLyrics.App.Infrastructure;
using FloatingLyrics.App.Overlay;
using FloatingLyrics.App.Settings.Pages;
using Wpf.Ui.Abstractions;

namespace FloatingLyrics.App.Settings;

/// <summary>
/// Creates each settings page the first time it is navigated to and keeps it
/// for the lifetime of the window, so switching sections preserves unsaved
/// edits and page state.
/// </summary>
internal sealed class SettingsPageProvider : INavigationViewPageProvider, IDisposable
{
    private readonly ConfigService _config;
    private readonly OverlayManager _overlay;
    private readonly MonitorService _monitors;
    private readonly LyricEngine _engine;
    private readonly HotkeyManager _hotkeys;
    private readonly Action<string, bool> _notify;
    private readonly Dictionary<Type, Page> _pages = [];
    private bool _disposed;

    public SettingsPageProvider(
        ConfigService config,
        OverlayManager overlay,
        MonitorService monitors,
        LyricEngine engine,
        HotkeyManager hotkeys,
        Action<string, bool> notify)
    {
        _config = config ?? throw new ArgumentNullException(nameof(config));
        _overlay = overlay ?? throw new ArgumentNullException(nameof(overlay));
        _monitors = monitors ?? throw new ArgumentNullException(nameof(monitors));
        _engine = engine ?? throw new ArgumentNullException(nameof(engine));
        _hotkeys = hotkeys ?? throw new ArgumentNullException(nameof(hotkeys));
        _notify = notify ?? throw new ArgumentNullException(nameof(notify));
    }

    public object? GetPage(Type pageType)
    {
        ArgumentNullException.ThrowIfNull(pageType);
        if (_disposed)
        {
            return null;
        }

        if (_pages.TryGetValue(pageType, out var cached))
        {
            return cached;
        }

        Page? page = null;
        if (pageType == typeof(OverviewPage))
        {
            page = new OverviewPage(_config, _overlay, _engine, _notify);
        }
        else if (pageType == typeof(PlaybackPage))
        {
            page = new PlaybackPage(_config, _engine, _notify);
        }
        else if (pageType == typeof(AppearancePage))
        {
            page = new AppearancePage(_config, _notify);
        }
        else if (pageType == typeof(AnimationPage))
        {
            page = new AnimationPage(_config, _notify);
        }
        else if (pageType == typeof(LayoutPage))
        {
            page = new LayoutPage(_config, _monitors, _notify);
        }
        else if (pageType == typeof(SystemPage))
        {
            page = new SystemPage(_config, _hotkeys, _notify);
        }

        if (page is not null)
        {
            _pages.Add(pageType, page);
        }

        return page;
    }

    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        foreach (var page in _pages.Values)
        {
            (page as IDisposable)?.Dispose();
        }

        _pages.Clear();
    }
}
