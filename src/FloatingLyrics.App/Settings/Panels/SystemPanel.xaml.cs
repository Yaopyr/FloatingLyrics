using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using FloatingLyrics.App.Infrastructure;
using FloatingLyrics.App.Settings.Controls;
using FloatingLyrics.App.Settings.Theme;
using FloatingLyrics.Core.Config;
using UserControl = System.Windows.Controls.UserControl;
using WpfButton = System.Windows.Controls.Button;
using WpfControl = System.Windows.Controls.Control;

namespace FloatingLyrics.App.Settings.Panels;

/// <summary>
/// The system inspector: autostart, taskbar widget, the experimental
/// any-player mode, the fullscreen note, the three global hotkeys with an
/// explicit save, config-directory access, a confirmed reset to defaults, a
/// manual update check and the about block with the repository link. Autostart
/// writes the per-user Run key and reads the actual value back; hotkeys are
/// registered before they are persisted and rolled back as a whole when any
/// registration fails.
/// </summary>
public sealed partial class SystemPanel : UserControl, IDisposable
{
    private readonly HotkeyField _toggleHotkey;
    private readonly HotkeyField _pauseHotkey;
    private readonly HotkeyField _settingsHotkey;

    private SettingsSession? _session;
    private HotkeySettingsController? _hotkeyController;
    private Func<bool>? _confirmResetAll;
    private Func<Task<UpdateCheckResult>>? _checkUpdates;
    private string? _releaseUrl;
    private bool _syncing;
    private bool _applying;
    private bool _disposed;

    public SystemPanel()
    {
        InitializeComponent();

        _toggleHotkey = new HotkeyField(ToggleHotkeyBox, ToggleHotkeyError, "显示/隐藏歌词");
        _pauseHotkey = new HotkeyField(PauseHotkeyBox, PauseHotkeyError, "暂停/恢复歌词");
        _settingsHotkey = new HotkeyField(SettingsHotkeyBox, SettingsHotkeyError, "打开设置");

        _toggleHotkey.CombinationChanged += OnHotkeyCombinationChanged;
        _pauseHotkey.CombinationChanged += OnHotkeyCombinationChanged;
        _settingsHotkey.CombinationChanged += OnHotkeyCombinationChanged;

        IsVisibleChanged += OnIsVisibleChanged;

        AutoStartSwitch.Checked += OnAutoStartChanged;
        AutoStartSwitch.Unchecked += OnAutoStartChanged;
        ShowTaskbarWidgetToggle.Checked += OnSystemToggleChanged;
        ShowTaskbarWidgetToggle.Unchecked += OnSystemToggleChanged;
        FollowAnyPlayerToggle.Checked += OnSystemToggleChanged;
        FollowAnyPlayerToggle.Unchecked += OnSystemToggleChanged;
        NeteaseMemoryClockToggle.Checked += OnSystemToggleChanged;
        NeteaseMemoryClockToggle.Unchecked += OnSystemToggleChanged;

        ApplyAbout();
        UpdateSaveHotkeysState();
    }

    /// <summary>Title shown above the panel body.</summary>
    internal string SectionTitle => TitleText.Text;

    /// <summary>Raised when the user asks to restore this scope's defaults.</summary>
    internal event EventHandler? ResetRequested;

    /// <summary>Binds the control to the session, the hotkey manager, the global reset gate
    /// and the manual update check.</summary>
    internal void Initialize(
        SettingsSession session,
        HotkeyManager hotkeys,
        Func<bool> confirmResetAll,
        Func<Task<UpdateCheckResult>> checkUpdates)
    {
        ArgumentNullException.ThrowIfNull(session);
        ArgumentNullException.ThrowIfNull(hotkeys);
        ArgumentNullException.ThrowIfNull(confirmResetAll);
        ArgumentNullException.ThrowIfNull(checkUpdates);

        _session = session;
        _confirmResetAll = confirmResetAll;
        _checkUpdates = checkUpdates;
        _hotkeyController = new HotkeySettingsController(
            hotkeys.TryRegister,
            config => session.Update(live =>
            {
                live.System.ToggleHotkey = config.System.ToggleHotkey;
                live.System.PauseHotkey = config.System.PauseHotkey;
                live.System.SettingsHotkey = config.System.SettingsHotkey;
            }),
            () => session.Current);

        _session.Changed += OnSessionChanged;
        LoadFromConfig(force: true);
    }

    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;

        _toggleHotkey.CombinationChanged -= OnHotkeyCombinationChanged;
        _pauseHotkey.CombinationChanged -= OnHotkeyCombinationChanged;
        _settingsHotkey.CombinationChanged -= OnHotkeyCombinationChanged;
        IsVisibleChanged -= OnIsVisibleChanged;

        AutoStartSwitch.Checked -= OnAutoStartChanged;
        AutoStartSwitch.Unchecked -= OnAutoStartChanged;
        ShowTaskbarWidgetToggle.Checked -= OnSystemToggleChanged;
        ShowTaskbarWidgetToggle.Unchecked -= OnSystemToggleChanged;
        FollowAnyPlayerToggle.Checked -= OnSystemToggleChanged;
        FollowAnyPlayerToggle.Unchecked -= OnSystemToggleChanged;
        NeteaseMemoryClockToggle.Checked -= OnSystemToggleChanged;
        NeteaseMemoryClockToggle.Unchecked -= OnSystemToggleChanged;

        _checkUpdates = null;
        _releaseUrl = null;

        if (_session is not null)
        {
            _session.Changed -= OnSessionChanged;
            _session = null;
        }
    }

    /// <summary>Opens the per-user configuration folder in Explorer.</summary>
    internal void OpenConfigDirectory()
    {
        try
        {
            Directory.CreateDirectory(AppPaths.Root);
            Process.Start(new ProcessStartInfo("explorer.exe", $"\"{AppPaths.Root}\"")
            {
                UseShellExecute = true,
            });
            _session?.Notify("已打开配置目录");
        }
        catch (Exception ex) when (ex is IOException
            or UnauthorizedAccessException
            or InvalidOperationException
            or Win32Exception)
        {
            _session?.Notify($"无法打开配置目录：{ex.Message}", isError: true);
        }
    }

    /// <summary>Runs a manual update check and shows the outcome inline.</summary>
    internal async Task CheckUpdatesAsync()
    {
        if (_disposed || _checkUpdates is null)
        {
            return;
        }

        CheckUpdatesButton.IsEnabled = false;
        OpenReleaseButton.Visibility = Visibility.Collapsed;
        SetUpdateStatus("正在检查…", "TextSecondary");

        try
        {
            var result = await _checkUpdates();
            ApplyUpdateResult(result);
        }
        catch (Exception ex)
        {
            // The delegate may throw outside the service's own error handling.
            AppLog.Warn($"Update check callback failed: {ex.GetType().Name}: {ex.Message}");
            ApplyUpdateResult(new UpdateCheckResult(UpdateCheckStatus.Failed, null, "无法完成检查"));
        }
        finally
        {
            // The window may have been closed while the check was in flight.
            if (!_disposed)
            {
                CheckUpdatesButton.IsEnabled = true;
            }
        }
    }

    /// <summary>Maps a check result to the inline status and the release link.</summary>
    internal void ApplyUpdateResult(UpdateCheckResult result)
    {
        if (_disposed)
        {
            return;
        }

        _releaseUrl = result.Status == UpdateCheckStatus.UpdateAvailable
            ? result.Update?.ReleaseUrl
            : null;
        OpenReleaseButton.Visibility = _releaseUrl is null
            ? Visibility.Collapsed
            : Visibility.Visible;

        var (text, token) = result.Status switch
        {
            UpdateCheckStatus.UpToDate => ("已是最新版本", "Success"),
            UpdateCheckStatus.UpdateAvailable => ($"发现新版本 {result.Update?.Tag}", "Success"),
            UpdateCheckStatus.Failed => ($"检查失败：{result.ErrorMessage}", "Danger"),
            _ => ("正在检查，请稍后重试", "TextSecondary"),
        };
        SetUpdateStatus(text, token);
    }

    /// <summary>
    /// Confirms and restores every scope. Shared by the maintenance button and
    /// the shell's <c>[⋯]</c> menu so both entry points behave identically.
    /// </summary>
    internal void RequestResetAll()
    {
        if (_disposed || _session is null || _confirmResetAll is null)
        {
            return;
        }

        if (!_confirmResetAll())
        {
            return;
        }

        // Defaults have autostart off; remove the Run entry before the config
        // reload so the switch and the registry cannot disagree.
        ClearAutoStartEntry();
        _session.Update(config => SettingsScopes.ResetAll(config));
        LoadFromConfig(force: true);
        _session.Notify("已恢复默认设置");
    }

    /// <summary>Removes the per-user Run entry; used when the system scope resets.</summary>
    internal static void ClearAutoStartEntry()
    {
        if (AutoStart.IsEnabled())
        {
            AutoStart.SetEnabled(false);
        }
    }

    /// <summary>Shows the about facts in a modal dialog; the menu entry uses this.</summary>
    internal void ShowAbout()
    {
        if (_disposed)
        {
            return;
        }

        var owner = Window.GetWindow(this);
        var ownerIsVisible = owner is { IsVisible: true };

        var dialog = new Window
        {
            Title = "关于 FloatingLyrics",
            Owner = ownerIsVisible ? owner : null,
            WindowStartupLocation = ownerIsVisible
                ? WindowStartupLocation.CenterOwner
                : WindowStartupLocation.CenterScreen,
            SizeToContent = SizeToContent.WidthAndHeight,
            ResizeMode = ResizeMode.NoResize,
            WindowStyle = WindowStyle.ToolWindow,
            ShowInTaskbar = false,
            MinWidth = 380,
        };

        var content = new StackPanel
        {
            Margin = new Thickness(20),
            MaxWidth = 460,
        };
        content.Children.Add(new TextBlock
        {
            Text = "FloatingLyrics 浮动歌词",
            FontSize = 15,
            FontWeight = FontWeights.SemiBold,
        });
        content.Children.Add(new TextBlock
        {
            Text = $"版本 {AboutInfo.Version()}",
            Margin = new Thickness(0, 6, 0, 0),
        });
        content.Children.Add(new TextBlock
        {
            Text = $"配置文件：{AboutInfo.ConfigFile()}",
            Margin = new Thickness(0, 6, 0, 0),
            TextWrapping = TextWrapping.Wrap,
        });
        content.Children.Add(new TextBlock
        {
            Text = AboutInfo.TechStack(),
            Margin = new Thickness(0, 6, 0, 0),
        });
        content.Children.Add(new TextBlock
        {
            Text = AboutInfo.PrivacyNotice(),
            Margin = new Thickness(0, 12, 0, 0),
            TextWrapping = TextWrapping.Wrap,
        });

        var close = new WpfButton
        {
            Content = "关闭",
            MinWidth = 72,
            Margin = new Thickness(0, 16, 0, 0),
            Padding = new Thickness(12, 4, 12, 4),
            HorizontalAlignment = System.Windows.HorizontalAlignment.Right,
            IsDefault = true,
            IsCancel = true,
        };
        close.Click += (_, _) => dialog.Close();
        content.Children.Add(close);

        dialog.Content = content;
        dialog.SetResourceReference(WpfControl.BackgroundProperty, ThemeTokens.ResourceKey("PanelBackground"));
        dialog.SetResourceReference(WpfControl.ForegroundProperty, ThemeTokens.ResourceKey("TextPrimary"));
        dialog.Loaded += (_, _) => close.Focus();

        try
        {
            dialog.ShowDialog();
        }
        catch (Exception ex)
        {
            AppLog.Warn($"About dialog could not be shown: {ex.Message}");
        }
    }

    private void OnSessionChanged(AppConfig config) => LoadFromConfig(force: false);

    /// <summary>Re-reads autostart when the system tab becomes visible again.</summary>
    private void OnIsVisibleChanged(object sender, DependencyPropertyChangedEventArgs e)
    {
        if (IsVisible)
        {
            RefreshAutoStart();
        }
    }

    private void RefreshAutoStart()
    {
        if (_disposed || _session is null)
        {
            return;
        }

        _syncing = true;
        try
        {
            AutoStartSwitch.IsChecked = AutoStart.IsEnabled();
        }
        finally
        {
            _syncing = false;
        }
    }

    /// <summary>
    /// Reloads the controls from the configuration. A non-forced load keeps the
    /// hotkey boxes the user already edited so an unrelated change cannot
    /// discard unsaved input.
    /// </summary>
    private void LoadFromConfig(bool force)
    {
        if (_disposed || _session is null)
        {
            return;
        }

        var system = _session.Current.System;

        _syncing = true;
        try
        {
            // The registry is the source of truth for autostart, but reading it on
            // every session change would hit HKCU while the user drags sliders on
            // another panel. Only read it when this panel is actually visible, or
            // when the configured value disagrees with what the switch shows.
            var autoStart = AutoStartSwitch.IsChecked == true;
            if (IsVisible || system.AutoStart != autoStart)
            {
                autoStart = AutoStart.IsEnabled();
            }

            AutoStartSwitch.IsChecked = autoStart;
            ShowTaskbarWidgetToggle.IsChecked = system.ShowTaskbarWidget;
            FollowAnyPlayerToggle.IsChecked = system.FollowAnyPlayer;
            NeteaseMemoryClockToggle.IsChecked = system.NeteaseMemoryClock;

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
            _syncing = false;
        }

        UpdateSaveHotkeysState();
    }

    /// <summary>Only a pending edit highlights the explicit save button (design §13).</summary>
    private void UpdateSaveHotkeysState()
    {
        var dirty = _toggleHotkey.IsDirty || _pauseHotkey.IsDirty || _settingsHotkey.IsDirty;
        SaveHotkeysButton.IsEnabled = dirty;
        SaveHotkeysButton.Opacity = dirty ? 1.0 : 0.6;
    }

    private void OnHotkeyCombinationChanged(object? sender, string combination) =>
        UpdateSaveHotkeysState();

    private void OnAutoStartChanged(object? sender, RoutedEventArgs e)
    {
        if (_syncing || _applying || _disposed || _session is null)
        {
            return;
        }

        var requested = AutoStartSwitch.IsChecked == true;
        AutoStart.SetEnabled(requested);
        var actual = AutoStart.IsEnabled();

        _applying = true;
        try
        {
            _session.Update(config => config.System.AutoStart = actual);
        }
        finally
        {
            _applying = false;
        }

        if (actual != requested)
        {
            _syncing = true;
            try
            {
                AutoStartSwitch.IsChecked = actual;
            }
            finally
            {
                _syncing = false;
            }

            _session.Notify("开机自启设置失败，请检查系统权限", isError: true);
            return;
        }

        _session.Notify(actual ? "已开启开机自启" : "已关闭开机自启");
    }

    private void OnSystemToggleChanged(object? sender, RoutedEventArgs e)
    {
        if (_syncing || _applying || _disposed || _session is null)
        {
            return;
        }

        if (ReferenceEquals(sender, ShowTaskbarWidgetToggle))
        {
            var value = ShowTaskbarWidgetToggle.IsChecked == true;
            _session.Update(config => config.System.ShowTaskbarWidget = value);
        }
        else if (ReferenceEquals(sender, FollowAnyPlayerToggle))
        {
            var value = FollowAnyPlayerToggle.IsChecked == true;
            _session.Update(config => config.System.FollowAnyPlayer = value);
        }
        else if (ReferenceEquals(sender, NeteaseMemoryClockToggle))
        {
            var value = NeteaseMemoryClockToggle.IsChecked == true;
            _session.Update(config => config.System.NeteaseMemoryClock = value);
        }
    }

    private void OnSaveHotkeysClick(object sender, RoutedEventArgs e)
    {
        if (_syncing || _applying || _disposed || _hotkeyController is null)
        {
            return;
        }

        var toggle = _toggleHotkey.Combination.Trim();
        var pause = _pauseHotkey.Combination.Trim();
        var settings = _settingsHotkey.Combination.Trim();

        var result = _hotkeyController.Save(toggle, pause, settings);
        LoadFromConfig(force: true);

        if (!result.Succeeded)
        {
            MarkHotkeyErrors(result.Failures);
            SetStatus(result.Message, isError: true);
            _session?.Notify(result.Message, isError: true);
            return;
        }

        SetStatus(result.Message, isError: false);
        _session?.Notify(result.Message);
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

    private void SetStatus(string text, bool isError)
    {
        HotkeyStatusText.Text = text;
        HotkeyStatusText.SetResourceReference(
            TextBlock.ForegroundProperty,
            ThemeTokens.ResourceKey(isError ? "Danger" : "Success"));
    }

    private void ApplyAbout()
    {
        AboutVersionText.Text = $"版本 {AboutInfo.Version()}";
        AboutConfigFileText.Text = AboutInfo.ConfigFile();
        AboutConfigFileText.ToolTip = AboutInfo.ConfigFile();
        RepositoryButton.Content = AboutInfo.RepositoryUrl;
        AboutTechStackText.Text = AboutInfo.TechStack();
        AboutPrivacyText.Text = AboutInfo.PrivacyNotice();
    }

    private void OnOpenConfigClick(object sender, RoutedEventArgs e) => OpenConfigDirectory();

    private void OnResetDefaultsClick(object sender, RoutedEventArgs e) => RequestResetAll();

    private void OnCheckUpdatesClick(object sender, RoutedEventArgs e) => _ = CheckUpdatesAsync();

    private void OnOpenReleaseClick(object sender, RoutedEventArgs e) => OpenLink(_releaseUrl);

    private void OnRepositoryClick(object sender, RoutedEventArgs e) => OpenLink(AboutInfo.RepositoryUrl);

    /// <summary>Opens a link with the shell; a failure is logged and shown inline.</summary>
    private void OpenLink(string? url)
    {
        if (_disposed || url is null)
        {
            return;
        }

        if (!OpenUrl(url))
        {
            SetUpdateStatus("无法打开链接", "Danger");
        }
    }

    private static bool OpenUrl(string url)
    {
        try
        {
            Process.Start(new ProcessStartInfo(url) { UseShellExecute = true });
            return true;
        }
        catch (Exception ex) when (ex is IOException
            or UnauthorizedAccessException
            or InvalidOperationException
            or Win32Exception)
        {
            AppLog.Warn($"Link could not be opened: {ex.Message}");
            return false;
        }
    }

    private void SetUpdateStatus(string text, string token)
    {
        UpdateStatusText.Text = text;
        UpdateStatusText.SetResourceReference(
            TextBlock.ForegroundProperty,
            ThemeTokens.ResourceKey(token));
    }

    private void OnResetClick(object sender, RoutedEventArgs e) =>
        ResetRequested?.Invoke(this, EventArgs.Empty);
}
