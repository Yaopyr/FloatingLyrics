using System.Windows.Threading;
using FloatingLyrics.App.Configuration;
using FloatingLyrics.App.Engine;
using FloatingLyrics.App.Overlay;

namespace FloatingLyrics.App.Infrastructure;

/// <summary>
/// One entry in the shared tray/taskbar menu. Separators carry no action.
/// </summary>
public sealed record AppMenuItem(string Text, Action? Invoke, bool IsSeparator = false)
{
    public static AppMenuItem Separator { get; } = new(string.Empty, null, true);
}

/// <summary>
/// Builds the command list shared by the tray icon and the taskbar widget.
/// Every action marshals to the WPF dispatcher, matching the tray callback
/// style so overlay/config touches always happen on the UI thread.
/// </summary>
public sealed class AppMenu
{
    private const double OffsetStepSeconds = 0.5;
    private const double OffsetLimitSeconds = 5;

    private readonly ConfigService _config;
    private readonly LyricEngine _engine;
    private readonly OverlayManager _overlay;
    private readonly Action _openSettings;
    private readonly Action _exit;
    private readonly Action<string?> _openNetease;
    private readonly Action _checkForUpdates;
    private readonly Dispatcher _dispatcher;

    public AppMenu(
        ConfigService config,
        LyricEngine engine,
        OverlayManager overlay,
        Action openSettings,
        Action exit,
        Action<string?> openNetease,
        Action checkForUpdates)
    {
        _config = config ?? throw new ArgumentNullException(nameof(config));
        _engine = engine ?? throw new ArgumentNullException(nameof(engine));
        _overlay = overlay ?? throw new ArgumentNullException(nameof(overlay));
        _openSettings = openSettings ?? throw new ArgumentNullException(nameof(openSettings));
        _exit = exit ?? throw new ArgumentNullException(nameof(exit));
        _openNetease = openNetease ?? throw new ArgumentNullException(nameof(openNetease));
        _checkForUpdates = checkForUpdates ?? throw new ArgumentNullException(nameof(checkForUpdates));
        _dispatcher = System.Windows.Application.Current?.Dispatcher ?? Dispatcher.CurrentDispatcher;
    }

    public IReadOnlyList<AppMenuItem> Build() =>
    [
        new AppMenuItem("显示/隐藏歌词", ToggleLyrics),
        new AppMenuItem("暂停/恢复歌词", TogglePause),
        AppMenuItem.Separator,
        new AppMenuItem("歌词偏移 −0.5s", () => NudgeOffset(-OffsetStepSeconds)),
        new AppMenuItem("歌词偏移 +0.5s", () => NudgeOffset(OffsetStepSeconds)),
        AppMenuItem.Separator,
        new AppMenuItem("打开网易云", OpenNetease),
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

    private void NudgeOffset(double delta) => Dispatch(() =>
    {
        _config.Update(config =>
            config.Lyrics.SyncOffsetSeconds = Math.Clamp(
                config.Lyrics.SyncOffsetSeconds + delta,
                -OffsetLimitSeconds,
                OffsetLimitSeconds));
        AppLog.Info(
            $"Lyric offset changed from menu: {_config.Current.Lyrics.SyncOffsetSeconds:0.0}s.");
    });

    private void OpenNetease() => Dispatch(() =>
    {
        AppLog.Info("NetEase client open requested from menu.");
        _openNetease(null);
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
