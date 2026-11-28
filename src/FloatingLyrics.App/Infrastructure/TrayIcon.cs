using System.Windows.Threading;
using FloatingLyrics.App.Configuration;
using FloatingLyrics.App.Engine;
using FloatingLyrics.App.Overlay;

namespace FloatingLyrics.App.Infrastructure;

/// <summary>
/// Owns the WinForms <see cref="NotifyIcon"/>. NotifyIcon callbacks are
/// marshalled onto the WPF dispatcher so every overlay/config touch happens on
/// the UI thread.
/// </summary>
public sealed class TrayIcon : IDisposable
{
    private const int TooltipMaxLength = 63;

    private readonly ConfigService _config;
    private readonly LyricEngine _engine;
    private readonly OverlayManager _overlay;
    private readonly Action _openSettings;
    private readonly Action _exit;
    private readonly Dispatcher _dispatcher;
    private readonly NotifyIcon _notifyIcon;
    private readonly ContextMenuStrip _menu;
    private bool _disposed;

    public TrayIcon(
        ConfigService config,
        LyricEngine engine,
        OverlayManager overlay,
        Action openSettings,
        Action exit)
    {
        _config = config ?? throw new ArgumentNullException(nameof(config));
        _engine = engine ?? throw new ArgumentNullException(nameof(engine));
        _overlay = overlay ?? throw new ArgumentNullException(nameof(overlay));
        _openSettings = openSettings ?? throw new ArgumentNullException(nameof(openSettings));
        _exit = exit ?? throw new ArgumentNullException(nameof(exit));
        _dispatcher = System.Windows.Application.Current?.Dispatcher ?? Dispatcher.CurrentDispatcher;

        _menu = new ContextMenuStrip();
        _menu.Items.Add(CreateItem("显示/隐藏歌词", ToggleLyrics));
        _menu.Items.Add(CreateItem("暂停/恢复歌词", TogglePause));
        _menu.Items.Add(new ToolStripSeparator());
        _menu.Items.Add(CreateItem("打开设置", OpenSettings));
        _menu.Items.Add(new ToolStripSeparator());
        _menu.Items.Add(CreateItem("歌词偏移 -0.5s", () => NudgeOffset(-0.5)));
        _menu.Items.Add(CreateItem("歌词偏移 +0.5s", () => NudgeOffset(0.5)));
        _menu.Items.Add(new ToolStripSeparator());
        _menu.Items.Add(CreateItem("重新登录", OpenSettings));
        _menu.Items.Add(new ToolStripSeparator());
        _menu.Items.Add(CreateItem("退出", Exit));

        _notifyIcon = new NotifyIcon
        {
            Icon = SystemIcons.Application,
            Text = BuildTooltip(_engine.Status),
            ContextMenuStrip = _menu,
            Visible = true,
        };
        _notifyIcon.DoubleClick += OnDoubleClick;

        _engine.StatusChanged += OnEngineStatusChanged;
    }

    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        _engine.StatusChanged -= OnEngineStatusChanged;
        _notifyIcon.DoubleClick -= OnDoubleClick;
        _notifyIcon.Visible = false;
        _notifyIcon.Dispose();
        _menu.Dispose();
    }

    /// <summary>
    /// Shows a non-blocking tray balloon, used for hotkey registration conflicts.
    /// </summary>
    public void ShowWarning(string message)
    {
        Dispatch(() =>
        {
            if (_disposed || string.IsNullOrWhiteSpace(message))
            {
                return;
            }

            try
            {
                _notifyIcon.BalloonTipTitle = "FloatingLyrics";
                _notifyIcon.BalloonTipText = message;
                _notifyIcon.BalloonTipIcon = ToolTipIcon.Warning;
                _notifyIcon.ShowBalloonTip(5000);
            }
            catch (Exception ex)
            {
                // A failed balloon (e.g. shell not ready) must not raise another
                // unhandled exception or recurse through the global handler.
                AppLog.Error("Tray warning balloon failed.", ex);
            }
        });
    }

    private ToolStripMenuItem CreateItem(string text, Action action)
    {
        var item = new ToolStripMenuItem(text);
        item.Click += (_, _) => Dispatch(action);
        return item;
    }

    private void ToggleLyrics()
    {
        if (_disposed)
        {
            return;
        }

        var visible = !_overlay.IsUserVisible;
        _overlay.SetUserVisible(visible);
        AppLog.Info($"Lyrics visibility toggled from tray: {visible}.");
    }

    private void TogglePause()
    {
        if (_disposed)
        {
            return;
        }

        _engine.TogglePause();
        AppLog.Info($"Lyrics pause toggled from tray: {_engine.IsPaused}.");
    }

    private void OpenSettings()
    {
        AppLog.Info("Settings requested from tray.");
        _openSettings();
    }

    private void NudgeOffset(double delta)
    {
        if (_disposed)
        {
            return;
        }

        _config.Update(config =>
            config.Lyrics.SyncOffsetSeconds = Math.Clamp(
                config.Lyrics.SyncOffsetSeconds + delta,
                -5,
                5));
        AppLog.Info(
            $"Lyric offset changed from tray: {_config.Current.Lyrics.SyncOffsetSeconds:0.0}s.");
    }

    private void Exit()
    {
        AppLog.Info("Exit requested from tray.");
        _exit();
    }

    private void OnDoubleClick(object? sender, EventArgs e) => Dispatch(OpenSettings);

    private void OnEngineStatusChanged(string status) => Dispatch(() => UpdateTooltip(status));

    private void UpdateTooltip(string status)
    {
        if (_disposed)
        {
            return;
        }

        _notifyIcon.Text = BuildTooltip(status);
    }

    private static string BuildTooltip(string status)
    {
        var text = string.IsNullOrWhiteSpace(status)
            ? "FloatingLyrics"
            : $"FloatingLyrics - {status}";
        return text.Length <= TooltipMaxLength ? text : text[..TooltipMaxLength];
    }

    private void Dispatch(Action action)
    {
        if (_disposed || _dispatcher.HasShutdownStarted || _dispatcher.HasShutdownFinished)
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
