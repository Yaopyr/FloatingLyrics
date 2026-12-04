using System.Diagnostics;
using System.IO;
using System.Reflection;
using System.Windows;
using System.Windows.Controls;
using FloatingLyrics.App.Configuration;
using FloatingLyrics.App.Infrastructure;
using FloatingLyrics.App.Settings.Controls;
using FloatingLyrics.Core.Config;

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
    private readonly HotkeyManager _hotkeys;
    private readonly HotkeyField _toggleHotkey;
    private readonly HotkeyField _pauseHotkey;
    private readonly HotkeyField _settingsHotkey;
    private bool _loading = true;
    private bool _applying;
    private bool _loadedOnce;

    public SystemPage(
        ConfigService config,
        HotkeyManager hotkeys,
        Action<string, bool> notify)
        : base(config, notify)
    {
        _hotkeys = hotkeys ?? throw new ArgumentNullException(nameof(hotkeys));

        InitializeComponent();

        _toggleHotkey = new HotkeyField(ToggleHotkeyBox, ToggleHotkeyError, "显示/隐藏歌词");
        _pauseHotkey = new HotkeyField(PauseHotkeyBox, PauseHotkeyError, "暂停/恢复歌词");
        _settingsHotkey = new HotkeyField(SettingsHotkeyBox, SettingsHotkeyError, "打开设置");
        _toggleHotkey.CombinationChanged += OnHotkeyCombinationChanged;
        _pauseHotkey.CombinationChanged += OnHotkeyCombinationChanged;
        _settingsHotkey.CombinationChanged += OnHotkeyCombinationChanged;

        AutoStartSwitch.Checked += OnAutoStartChanged;
        AutoStartSwitch.Unchecked += OnAutoStartChanged;

        AboutVersionText.Text = $"版本 {GetVersion()}";
        AboutConfigPathText.Text = AppPaths.ConfigFile;
        AboutConfigPathText.ToolTip = AppPaths.ConfigFile;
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

        // The cached page unloads when another section is shown; only the
        // first load may override hotkey edits the user has not saved yet.
        LoadFromConfig(force: !_loadedOnce);
        _loadedOnce = true;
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
            AutoStartSwitch.IsChecked = AutoStart.IsEnabled();
            if (HotkeyLoadPolicy.ShouldApply(force, _toggleHotkey.IsDirty))
            {
                _toggleHotkey.Combination = system.ToggleHotkey;
                _toggleHotkey.HasError = false;
            }

            if (HotkeyLoadPolicy.ShouldApply(force, _pauseHotkey.IsDirty))
            {
                _pauseHotkey.Combination = system.PauseHotkey;
                _pauseHotkey.HasError = false;
            }

            if (HotkeyLoadPolicy.ShouldApply(force, _settingsHotkey.IsDirty))
            {
                _settingsHotkey.Combination = system.SettingsHotkey;
                _settingsHotkey.HasError = false;
            }

            if (force)
            {
                // A forced reload supersedes pending edits even when the value
                // did not change, in which case the external assignment leaves
                // the dirty flag untouched.
                _toggleHotkey.ClearDirty();
                _pauseHotkey.ClearDirty();
                _settingsHotkey.ClearDirty();
            }
        }
        finally
        {
            _loading = false;
        }
    }

    private void OnAutoStartChanged(object? sender, RoutedEventArgs e)
    {
        if (_loading || _applying)
        {
            return;
        }

        var requested = AutoStartSwitch.IsChecked == true;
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
                AutoStartSwitch.IsChecked = actual;
            }
            finally
            {
                _loading = false;
            }

            SetStatus("开机自启设置失败，请检查系统权限", isError: true);
            Notify("开机自启设置失败，请检查系统权限", true);
            return;
        }

        var message = actual ? "已开启开机自启" : "已关闭开机自启";
        SetStatus(message, isError: false);
        Notify(message);
    }

    private void OnHotkeyCombinationChanged(object? sender, string value) => SaveHotkeys();

    private void SaveHotkeys()
    {
        if (_loading || _applying)
        {
            return;
        }

        var toggle = _toggleHotkey.Combination.Trim();
        var pause = _pauseHotkey.Combination.Trim();
        var settings = _settingsHotkey.Combination.Trim();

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
            SetStatus(message, isError: true);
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
        SetStatus("热键已保存并生效", isError: false);
        Notify("热键已保存并生效");
    }

    private void OnClearHotkeyClick(object sender, RoutedEventArgs e)
    {
        if (sender is not Wpf.Ui.Controls.Button { Tag: string target })
        {
            return;
        }

        switch (target)
        {
            case "Toggle":
                _toggleHotkey.Clear();
                break;
            case "Pause":
                _pauseHotkey.Clear();
                break;
            case "Settings":
                _settingsHotkey.Clear();
                break;
        }
    }

    private void MarkHotkeyErrors(IReadOnlyList<HotkeyFailure> failures)
    {
        foreach (var failure in failures)
        {
            switch (failure.Action)
            {
                case "显示/隐藏歌词":
                    _toggleHotkey.HasError = true;
                    break;
                case "暂停/恢复歌词":
                    _pauseHotkey.HasError = true;
                    break;
                case "打开设置":
                    _settingsHotkey.HasError = true;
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
            SetStatus("已打开配置目录", isError: false);
        }
        catch (Exception ex) when (ex is IOException
            or UnauthorizedAccessException
            or InvalidOperationException
            or System.ComponentModel.Win32Exception)
        {
            SetStatus($"无法打开配置目录：{ex.Message}", isError: true);
        }
    }

    private async void OnResetDefaultsClick(object sender, RoutedEventArgs e)
    {
        if (_loading || _applying)
        {
            return;
        }

        var confirm = new Wpf.Ui.Controls.MessageBox
        {
            Owner = Window.GetWindow(this),
            Title = "恢复默认设置",
            Content = "将恢复所有设置为默认值，确定继续吗？",
            PrimaryButtonText = "恢复",
            CloseButtonText = "取消",
        };
        if (await confirm.ShowDialogAsync() != Wpf.Ui.Controls.MessageBoxResult.Primary)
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
        SetStatus("已恢复默认设置", isError: false);
    }

    private void SetStatus(string text, bool isError)
    {
        HotkeyStatusText.Text = text;
        HotkeyStatusText.SetResourceReference(
            TextBlock.ForegroundProperty,
            isError ? "SystemFillColorCriticalBrush" : "SystemFillColorSuccessBrush");
    }
}
