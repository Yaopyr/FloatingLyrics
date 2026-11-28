using System.Diagnostics;
using System.IO;
using System.Reflection;
using System.Windows;
using System.Windows.Media;
using FloatingLyrics.App.Configuration;
using FloatingLyrics.App.Infrastructure;
using FloatingLyrics.App.Overlay;
using FloatingLyrics.Core.Config;
using Brush = System.Windows.Media.Brush;
using Color = System.Windows.Media.Color;
using MessageBox = System.Windows.MessageBox;
using UserControl = System.Windows.Controls.UserControl;

namespace FloatingLyrics.App.Settings;

/// <summary>
/// System settings: fullscreen auto-hide, per-user autostart, the taskbar
/// widget switch, the three global hotkeys, config directory access, a
/// confirmed reset to defaults and an about card. Hotkey edits are validated
/// by <see cref="HotkeyManager.TryRegister"/> before they are written to the
/// configuration; a rejected combination restores both the manager and the
/// text boxes.
/// </summary>
public partial class SystemTab : UserControl
{
    private static readonly Brush SuccessBrush = new SolidColorBrush(Color.FromRgb(0x7B, 0xD8, 0x8F));
    private static readonly Brush ErrorBrush = new SolidColorBrush(Color.FromRgb(0xFF, 0x8A, 0x94));

    private readonly ConfigService _config;
    private readonly HotkeyManager _hotkeys;
    private readonly OverlayManager _overlay;
    private readonly FullscreenService _fullscreen;
    private readonly Action _onSaved;
    private bool _loading = true;
    private bool _applying;

    public SystemTab(
        ConfigService config,
        HotkeyManager hotkeys,
        OverlayManager overlay,
        FullscreenService fullscreen,
        Action onSaved)
    {
        _config = config ?? throw new ArgumentNullException(nameof(config));
        _hotkeys = hotkeys ?? throw new ArgumentNullException(nameof(hotkeys));
        _overlay = overlay ?? throw new ArgumentNullException(nameof(overlay));
        _fullscreen = fullscreen ?? throw new ArgumentNullException(nameof(fullscreen));
        _onSaved = onSaved ?? throw new ArgumentNullException(nameof(onSaved));

        InitializeComponent();
        AboutVersionText.Text = $"版本 {GetVersion()}";
        Loaded += OnLoaded;
        Unloaded += OnUnloaded;
        _loading = false;
    }

    private static string GetVersion()
    {
        var assembly = typeof(SystemTab).Assembly;
        var informational = assembly
            .GetCustomAttribute<AssemblyInformationalVersionAttribute>()
            ?.InformationalVersion;
        if (!string.IsNullOrWhiteSpace(informational))
        {
            return informational.Split('+')[0];
        }

        return assembly.GetName().Version?.ToString(3) ?? "1.0.0";
    }

    private void OnLoaded(object sender, RoutedEventArgs e)
    {
        _config.Changed += OnConfigChanged;
        LoadFromConfig();
    }

    private void OnUnloaded(object sender, RoutedEventArgs e)
    {
        _config.Changed -= OnConfigChanged;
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
        var system = _config.Current.System;

        _loading = true;
        try
        {
            HideOnFullscreenCheck.IsChecked = system.HideOnFullscreen;
            AutoStartCheck.IsChecked = AutoStart.IsEnabled();
            ShowTaskbarWidgetCheck.IsChecked = system.ShowTaskbarWidget;
            ToggleHotkeyBox.Text = system.ToggleHotkey;
            PauseHotkeyBox.Text = system.PauseHotkey;
            SettingsHotkeyBox.Text = system.SettingsHotkey;
        }
        finally
        {
            _loading = false;
        }
    }

    private void OnHideOnFullscreenChanged(object sender, RoutedEventArgs e)
    {
        if (_loading || _applying)
        {
            return;
        }

        var hideOnFullscreen = HideOnFullscreenCheck.IsChecked == true;
        _applying = true;
        try
        {
            _config.Update(config => config.System.HideOnFullscreen = hideOnFullscreen);
        }
        finally
        {
            _applying = false;
        }

        if (!hideOnFullscreen)
        {
            // Re-enable lyrics immediately instead of waiting for the next
            // fullscreen transition.
            _overlay.SetFullscreenHidden(false);
        }
        else if (_fullscreen.IsFullscreen)
        {
            // Enabling the option while already fullscreen hides lyrics now.
            _overlay.SetFullscreenHidden(true);
        }

        _onSaved();
    }

    private void OnAutoStartChanged(object sender, RoutedEventArgs e)
    {
        if (_loading || _applying)
        {
            return;
        }

        var requested = AutoStartCheck.IsChecked == true;
        AutoStart.SetEnabled(requested);
        var actual = AutoStart.IsEnabled();

        _applying = true;
        try
        {
            _config.Update(config => config.System.AutoStart = actual);
        }
        finally
        {
            _applying = false;
        }

        if (actual != requested)
        {
            _loading = true;
            try
            {
                AutoStartCheck.IsChecked = actual;
            }
            finally
            {
                _loading = false;
            }

            SetHotkeyStatus("开机自启设置失败，请检查系统权限", ErrorBrush);
            return;
        }

        SetHotkeyStatus(actual ? "已开启开机自启" : "已关闭开机自启", SuccessBrush);
        _onSaved();
    }

    private void OnShowTaskbarWidgetChanged(object sender, RoutedEventArgs e)
    {
        if (_loading || _applying)
        {
            return;
        }

        var show = ShowTaskbarWidgetCheck.IsChecked == true;
        _applying = true;
        try
        {
            _config.Update(config => config.System.ShowTaskbarWidget = show);
        }
        finally
        {
            _applying = false;
        }

        _onSaved();
    }

    private void OnSaveHotkeysClick(object sender, RoutedEventArgs e)
    {
        if (_loading || _applying)
        {
            return;
        }

        var toggle = ToggleHotkeyBox.Text.Trim();
        var pause = PauseHotkeyBox.Text.Trim();
        var settings = SettingsHotkeyBox.Text.Trim();

        var result = _hotkeys.TryRegister(toggle, pause, settings);
        if (!result.AllSucceeded)
        {
            // Restore the manager to the persisted combinations so a partial
            // registration cannot leave the running app inconsistent.
            var current = _config.Current.System;
            _hotkeys.TryRegister(current.ToggleHotkey, current.PauseHotkey, current.SettingsHotkey);
            LoadFromConfig();

            var details = string.Join(
                "；",
                result.Failures.Select(failure => $"{failure.Action}“{failure.Combination}”：{failure.Message}"));
            SetHotkeyStatus($"热键未保存，已回滚：{details}", ErrorBrush);
            return;
        }

        _applying = true;
        try
        {
            _config.Update(config =>
            {
                config.System.ToggleHotkey = toggle;
                config.System.PauseHotkey = pause;
                config.System.SettingsHotkey = settings;
            });
        }
        finally
        {
            _applying = false;
        }

        LoadFromConfig();
        SetHotkeyStatus("热键已保存并生效", SuccessBrush);
        _onSaved();
    }

    private void OnOpenConfigClick(object sender, RoutedEventArgs e)
    {
        try
        {
            Directory.CreateDirectory(AppPaths.Root);
            Process.Start(new ProcessStartInfo("explorer.exe", $"\"{AppPaths.Root}\"")
            {
                UseShellExecute = true,
            });
            SetHotkeyStatus("已打开配置目录", SuccessBrush);
        }
        catch (Exception ex) when (ex is IOException
            or UnauthorizedAccessException
            or InvalidOperationException
            or System.ComponentModel.Win32Exception)
        {
            SetHotkeyStatus($"无法打开配置目录：{ex.Message}", ErrorBrush);
        }
    }

    private void OnResetDefaultsClick(object sender, RoutedEventArgs e)
    {
        if (_loading || _applying)
        {
            return;
        }

        var confirmed = MessageBox.Show(
            "将恢复所有设置为默认值，确定继续吗？",
            "恢复默认设置",
            MessageBoxButton.YesNo,
            MessageBoxImage.Warning,
            MessageBoxResult.No) == MessageBoxResult.Yes;
        if (!confirmed)
        {
            return;
        }

        _applying = true;
        try
        {
            _config.Update(config =>
            {
                var defaults = AppConfig.CreateDefault();
                config.Appearance = defaults.Appearance;
                config.Animation = defaults.Animation;
                config.Layout = defaults.Layout;
                config.Lyrics = defaults.Lyrics;
                config.System = defaults.System;
            });
        }
        finally
        {
            _applying = false;
        }

        // Defaults have autostart off; remove an existing startup entry so the
        // registry and the configuration stay consistent after a reset.
        if (AutoStart.IsEnabled())
        {
            AutoStart.SetEnabled(false);
        }

        LoadFromConfig();
        SetHotkeyStatus("已恢复默认设置", SuccessBrush);
        _onSaved();
    }

    private void SetHotkeyStatus(string text, Brush brush)
    {
        HotkeyStatusText.Text = text;
        HotkeyStatusText.Foreground = brush;
    }
}
