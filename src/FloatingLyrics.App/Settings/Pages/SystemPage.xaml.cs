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

namespace FloatingLyrics.App.Settings.Pages;

/// <summary>
/// System settings: fullscreen auto-hide, per-user autostart, the three global
/// hotkeys, config directory access, a confirmed reset to defaults and an about
/// card. Hotkey edits are validated by <see cref="HotkeyManager.TryRegister"/>
/// before they are written to the configuration; a rejected combination
/// restores both the manager and the hotkey boxes.
/// </summary>
public partial class SystemPage : UserControl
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

    public SystemPage(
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
        var assembly = typeof(SystemPage).Assembly;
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
            HideOnFullscreenSwitch.IsOn = system.HideOnFullscreen;
            AutoStartSwitch.IsOn = AutoStart.IsEnabled();
            ToggleHotkeyBox.Combination = system.ToggleHotkey;
            PauseHotkeyBox.Combination = system.PauseHotkey;
            SettingsHotkeyBox.Combination = system.SettingsHotkey;
            ToggleHotkeyBox.HasError = false;
            PauseHotkeyBox.HasError = false;
            SettingsHotkeyBox.HasError = false;
        }
        finally
        {
            _loading = false;
        }
    }

    private void OnHideOnFullscreenChanged(object sender, RoutedPropertyChangedEventArgs<bool> e)
    {
        if (_loading || _applying)
        {
            return;
        }

        var hideOnFullscreen = HideOnFullscreenSwitch.IsOn;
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

    private void OnAutoStartChanged(object sender, RoutedPropertyChangedEventArgs<bool> e)
    {
        if (_loading || _applying)
        {
            return;
        }

        var requested = AutoStartSwitch.IsOn;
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
                AutoStartSwitch.IsOn = actual;
            }
            finally
            {
                _loading = false;
            }

            SetStatus("开机自启设置失败，请检查系统权限", ErrorBrush);
            return;
        }

        SetStatus(actual ? "已开启开机自启" : "已关闭开机自启", SuccessBrush);
        _onSaved();
    }

    private void OnSaveHotkeysClick(object sender, RoutedEventArgs e)
    {
        if (_loading || _applying)
        {
            return;
        }

        var toggle = ToggleHotkeyBox.Combination.Trim();
        var pause = PauseHotkeyBox.Combination.Trim();
        var settings = SettingsHotkeyBox.Combination.Trim();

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
            MarkHotkeyErrors(result.Failures);
            SetStatus($"热键未保存，已回滚：{details}", ErrorBrush);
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
        SetStatus("热键已保存并生效", SuccessBrush);
        _onSaved();
    }

    private void MarkHotkeyErrors(IReadOnlyList<HotkeyFailure> failures)
    {
        foreach (var failure in failures)
        {
            switch (failure.Action)
            {
                case "显示/隐藏歌词":
                    ToggleHotkeyBox.HasError = true;
                    break;
                case "暂停/恢复歌词":
                    PauseHotkeyBox.HasError = true;
                    break;
                case "打开设置":
                    SettingsHotkeyBox.HasError = true;
                    break;
            }
        }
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
            SetStatus("已打开配置目录", SuccessBrush);
        }
        catch (Exception ex) when (ex is IOException
            or UnauthorizedAccessException
            or InvalidOperationException
            or System.ComponentModel.Win32Exception)
        {
            SetStatus($"无法打开配置目录：{ex.Message}", ErrorBrush);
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
        SetStatus("已恢复默认设置", SuccessBrush);
        _onSaved();
    }

    private void SetStatus(string text, Brush brush)
    {
        HotkeyStatusText.Text = text;
        HotkeyStatusText.Foreground = brush;
    }
}
