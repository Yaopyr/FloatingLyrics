using System.Windows.Threading;
using FloatingLyrics.App.Configuration;
using FloatingLyrics.App.Engine;
using FloatingLyrics.App.Overlay;

namespace FloatingLyrics.App.Infrastructure;

/// <summary>
/// One entry in the shared tray/taskbar menu. Separators carry no action.
/// A checked entry renders a leading checkmark in the menu window.
/// </summary>
public sealed record AppMenuItem(string Text, Action? Invoke, bool IsSeparator = false, bool IsChecked = false)
{
    public static AppMenuItem Separator { get; } = new(string.Empty, null, true);
}

/// <summary>
/// Builds the command list shared by the tray icon and the taskbar widget.
/// Every action marshals to the WPF dispatcher, matching the tray callback
/// style so overlay touches always happen on the UI thread.
/// </summary>
public sealed class AppMenu
{
    private readonly LyricEngine _engine;
    private readonly OverlayManager _overlay;
    private readonly ConfigService _config;
    private readonly Action _openSettings;
    private readonly Action _exit;
    private readonly Action _checkForUpdates;
    private readonly Dispatcher _dispatcher;

    public AppMenu(
        LyricEngine engine,
        OverlayManager overlay,
        ConfigService config,
        Action openSettings,
        Action exit,
        Action checkForUpdates)
    {
        _engine = engine ?? throw new ArgumentNullException(nameof(engine));
        _overlay = overlay ?? throw new ArgumentNullException(nameof(overlay));
        _config = config ?? throw new ArgumentNullException(nameof(config));
        _openSettings = openSettings ?? throw new ArgumentNullException(nameof(openSettings));
        _exit = exit ?? throw new ArgumentNullException(nameof(exit));
        _checkForUpdates = checkForUpdates ?? throw new ArgumentNullException(nameof(checkForUpdates));
        _dispatcher = System.Windows.Application.Current?.Dispatcher ?? Dispatcher.CurrentDispatcher;
    }

    public IReadOnlyList<AppMenuItem> Build() =>
    [
        new AppMenuItem("显示/隐藏歌词", ToggleLyrics),
        new AppMenuItem("暂停/恢复歌词", TogglePause),
        new AppMenuItem("任务栏小组件", ToggleTaskbarWidget, IsChecked: _config.Current.System.ShowTaskbarWidget),
        AppMenuItem.Separator,
        new AppMenuItem("打开设置", OpenSettings),
        new AppMenuItem("检查更新", CheckForUpdates),
        AppMenuItem.Separator,
        new AppMenuItem("退出", Exit),
    ];

    private void CheckForUpdates() => Dispatch(_checkForUpdates);

    private void ToggleLyrics() => Dispatch(() =>
    {
        var visible = !_overlay.IsUserVisible;
        _overlay.SetUserVisible(visible);
        AppLog.Info($"Lyrics visibility toggled from menu: {visible}.");
    });

    private void TogglePause() => Dispatch(() =>
    {
        // This pauses the lyric timeline, not the music player.
        _engine.TogglePause();
        AppLog.Info($"Lyrics pause toggled from menu: {_engine.IsPaused}.");
    });

    private void ToggleTaskbarWidget() => Dispatch(() =>
    {
        // Flip through the existing config channel: the change event syncs the
        // widget controller and the settings panel toggle automatically.
        _config.Update(c => c.System.ShowTaskbarWidget = !c.System.ShowTaskbarWidget);
        AppLog.Info($"Taskbar widget toggled from menu: {_config.Current.System.ShowTaskbarWidget}.");
    });

    private void OpenSettings() => Dispatch(() =>
    {
        AppLog.Info("Settings requested from menu.");
        _openSettings();
    });

    private void Exit() => Dispatch(() =>
    {
        AppLog.Info("Exit requested from menu.");
        _exit();
    });

    private void Dispatch(Action action)
    {
        if (_dispatcher.HasShutdownStarted || _dispatcher.HasShutdownFinished)
        {
            return;
        }

        if (_dispatcher.CheckAccess())
        {
            action();
        }
        else
        {
            _dispatcher.BeginInvoke(DispatcherPriority.Background, action);
        }
    }
}
