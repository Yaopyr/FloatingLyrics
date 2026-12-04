using System.Diagnostics;
using System.IO;
using System.Reflection;
using System.Windows;
using System.Windows.Media;
using FloatingLyrics.App.Configuration;
using FloatingLyrics.App.Infrastructure;
using FloatingLyrics.App.Settings.Controls;
using FloatingLyrics.Core.Config;
using Brush = System.Windows.Media.Brush;
using Color = System.Windows.Media.Color;
using MessageBox = System.Windows.MessageBox;

namespace FloatingLyrics.App.Settings.Pages;

/// <summary>
/// System settings: per-user autostart, the three global hotkeys, config
/// directory access, a confirmed reset to defaults and an about card. Hotkey
/// edits are validated by <see cref="HotkeyManager.TryRegister"/> before they
/// are written to the configuration; a rejected combination restores both the
/// manager and the hotkey boxes.
/// </summary>
public partial class SystemPage : SettingsPageBase
{
    private static readonly Brush SuccessBrush = new SolidColorBrush(Color.FromRgb(0x7B, 0xD8, 0x8F));
    private static readonly Brush ErrorBrush = new SolidColorBrush(Color.FromRgb(0xFF, 0x8A, 0x94));

    private readonly HotkeyManager _hotkeys;
    private bool _loading = true;
    private bool _applying;

    public SystemPage(
        ConfigService config,
        HotkeyManager hotkeys,
        Action<string, bool> notify)
        : base(config, notify)
    {
        _hotkeys = hotkeys ?? throw new ArgumentNullException(nameof(hotkeys));

        InitializeComponent();
        AboutVersionText.Text = $"版本 {GetVersion()}";
        Loaded += OnLoaded;
        Unloaded += OnUnloaded;
        _loading = false;
    }

    protected override string SectionTitle => "系统";

    protected override void ResetScope(AppConfig config) =>
        SettingsResetScopes.ResetSystem(config);

    protected override void BeforeReset()
    {
        // Defaults have autostart off; clear the Run entry before the page
        // reloads so it does not briefly show the stale state.
        if (AutoStart.IsEnabled())
        {
            AutoStart.SetEnabled(false);
        }
    }

    protected override void ReloadFromConfig() => LoadFromConfig(force: true);

    private async void OnResetPageClick(object sender, RoutedEventArgs e) => await ResetPageAsync();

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
        Config.Changed += OnConfigChanged;
        LoadFromConfig(force: true);
    }

    private void OnUnloaded(object sender, RoutedEventArgs e)
    {
        Config.Changed -= OnConfigChanged;
    }

    private void OnConfigChanged(AppConfig config)
    {
        if (_loading || _applying)
        {
            return;
        }

        LoadFromConfig(force: false);
    }

    /// <summary>
    /// Reloads the controls from the configuration. A non-forced load keeps
    /// hotkey boxes the user already edited (dirty) so an unrelated change on
    /// another page cannot discard their input.
    /// </summary>
    private void LoadFromConfig(bool force)
    {
        var system = Config.Current.System;

        _loading = true;
        try
        {
            AutoStartSwitch.IsOn = AutoStart.IsEnabled();
            if (HotkeyLoadPolicy.ShouldApply(force, ToggleHotkeyBox.IsDirty))
            {
                ToggleHotkeyBox.Combination = system.ToggleHotkey;
                ToggleHotkeyBox.HasError = false;
            }

            if (HotkeyLoadPolicy.ShouldApply(force, PauseHotkeyBox.IsDirty))
            {
                PauseHotkeyBox.Combination = system.PauseHotkey;
                PauseHotkeyBox.HasError = false;
            }

            if (HotkeyLoadPolicy.ShouldApply(force, SettingsHotkeyBox.IsDirty))
            {
                SettingsHotkeyBox.Combination = system.SettingsHotkey;
                SettingsHotkeyBox.HasError = false;
            }

            if (force)
            {
                // A forced reload supersedes pending edits even when the value
                // did not change, in which case the DP callback never runs.
                ToggleHotkeyBox.ClearDirty();
                PauseHotkeyBox.ClearDirty();
                SettingsHotkeyBox.ClearDirty();
            }
        }
        finally
        {
            _loading = false;
        }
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
            Config.Update(config => config.System.AutoStart = actual);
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
            Notify("开机自启设置失败，请检查系统权限", true);
            return;
        }

        var message = actual ? "已开启开机自启" : "已关闭开机自启";
        SetStatus(message, SuccessBrush);
        Notify(message);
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
            var current = Config.Current.System;
            _hotkeys.TryRegister(current.ToggleHotkey, current.PauseHotkey, current.SettingsHotkey);
            LoadFromConfig(force: true);

            var details = string.Join(
                "；",
                result.Failures.Select(failure => $"{failure.Action}“{failure.Combination}”：{failure.Message}"));
            MarkHotkeyErrors(result.Failures);
            var message = $"热键未保存，已回滚：{details}";
            SetStatus(message, ErrorBrush);
            Notify(message, true);
            return;
        }

        _applying = true;
        try
        {
            Config.Update(config =>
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

        LoadFromConfig(force: true);
        SetStatus("热键已保存并生效", SuccessBrush);
        Notify("热键已保存并生效");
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
            Config.Update(config =>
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

        LoadFromConfig(force: true);
        SetStatus("已恢复默认设置", SuccessBrush);
    }

    private void SetStatus(string text, Brush brush)
    {
        HotkeyStatusText.Text = text;
        HotkeyStatusText.Foreground = brush;
    }
}
