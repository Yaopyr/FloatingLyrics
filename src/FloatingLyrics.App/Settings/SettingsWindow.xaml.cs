using System;
using System.ComponentModel;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Media.Media3D;
using System.Windows.Threading;
using FloatingLyrics.App.Configuration;
using FloatingLyrics.App.Engine;
using FloatingLyrics.App.Infrastructure;
using FloatingLyrics.App.Overlay;
using FloatingLyrics.App.Overlay.Rendering;
using FloatingLyrics.App.Playback;
using FloatingLyrics.App.Settings.Controls;
using FloatingLyrics.App.Settings.Panels;
using FloatingLyrics.App.Settings.Stage;
using FloatingLyrics.App.Settings.Theme;
using FloatingLyrics.Core.Config;
using FloatingLyrics.Core.Materials;
using WpfButton = System.Windows.Controls.Button;
using WpfButtonBase = System.Windows.Controls.Primitives.ButtonBase;
using WpfComboBox = System.Windows.Controls.ComboBox;
using WpfControl = System.Windows.Controls.Control;
using WpfMenuItem = System.Windows.Controls.MenuItem;
using WpfOrientation = System.Windows.Controls.Orientation;
using WpfTextBoxBase = System.Windows.Controls.Primitives.TextBoxBase;

namespace FloatingLyrics.App.Settings;

/// <summary>
/// The stage-based settings shell: a 48 px top bar with the song capsule and
/// the preview/menu actions, a left column with the live stage, and a right
/// inspector with three sections. The window is destroyed on close (the next
/// request builds a fresh instance) and owns its <see cref="SettingsSession"/>,
/// the system-theme controller and the in-window stage.
/// </summary>
internal sealed partial class SettingsWindow : HandyControl.Controls.Window, IDisposable
{
    private const string PreviewText = "让歌词漂浮在屏幕之上";
    private const string PreviewTranslation = "实时预览";
    private const int WmSysCommand = 0x0112;
    private const int ScRestore = 0xF120;
    private const int ScCommandMask = 0xFFF0;

    private readonly ConfigService _config;
    private readonly OverlayManager _overlay;
    private readonly MonitorService _monitors;
    private readonly LyricEngine _engine;
    private readonly HotkeyManager _hotkeys;
    private readonly MaterialCapabilityService? _materialCapabilities;
    private readonly SettingsSession _session;
    private readonly SystemThemeController _theme = new();
    private readonly DispatcherTimer _notificationTimer;
    private readonly DispatcherTimer _songTimer;
    private DateTimeOffset? _noSampleSince;
    private bool _lastHadSample;
    private bool _guideDismissed;
    private bool _disposed;
    private bool _closed;
    private bool _cleanedUp;
    private NativeMethods.WndProcDelegate? _windowProc;
    private IntPtr _originalWindowProc;

    public SettingsWindow(
        ConfigService config,
        OverlayManager overlay,
        MonitorService monitors,
        LyricEngine engine,
        HotkeyManager hotkeys,
        Func<Task<UpdateCheckResult>> checkUpdates,
        MaterialCapabilityService? materialCapabilities = null)
    {
        _config = config ?? throw new ArgumentNullException(nameof(config));
        _overlay = overlay ?? throw new ArgumentNullException(nameof(overlay));
        _monitors = monitors ?? throw new ArgumentNullException(nameof(monitors));
        _engine = engine ?? throw new ArgumentNullException(nameof(engine));
        _hotkeys = hotkeys ?? throw new ArgumentNullException(nameof(hotkeys));
        ArgumentNullException.ThrowIfNull(checkUpdates);
        _materialCapabilities = materialCapabilities;

        InitializeComponent();

        // The session must be created on the UI thread: its status timer uses
        // Dispatcher.CurrentDispatcher.
        _session = new SettingsSession(_config);
        _session.Changed += OnSessionChanged;
        _session.SaveStatusChanged += OnSaveStatusChanged;
        _session.Notified += OnNotified;

        // The engine owns the live 封面调色板 of the current track; the stage
        // and the read-only swatches follow it and fall back to the
        // 演示封面调色板 while it is empty (no playback, no cover).
        Stage.CoverPaletteSource = _engine.CoverPaletteSource;
        Stage.Config = _session.Current;
        Topology.Initialize(_monitors, _session);
        LayoutBar.Initialize(_session);
        LayoutBar.ResetRequested += OnLayoutResetRequested;

        // Real glass capabilities come from the app's capability service; null
        // (tests, unsupported hosts) keeps the safe "glass unavailable" set so
        // an active material shows the material fallback hint. With an active
        // material the runtime probe is requested lazily here too, so a capable
        // machine does not show the fallback hint merely because no overlay
        // line has been prepared yet; a probe failure or a closed environment
        // gate still resolves to the fallback and shows the hint. The panel
        // also follows later capability changes, for example after a glass
        // failure degraded the material.
        AppearanceSection.Initialize(
            _session,
            _engine.CoverPaletteSource,
            _materialCapabilities?.GetCapabilities(MaterialCapabilityService.IsMaterialActive(_session.Current.Appearance))
                ?? GlyphMaterialCapabilities.Unavailable);
        if (_materialCapabilities is not null)
        {
            _materialCapabilities.Changed += OnMaterialCapabilitiesChanged;
        }

        AppearanceSection.ResetRequested += OnAppearanceResetRequested;
        AnimationSection.Initialize(_session);
        AnimationSection.ResetRequested += OnAnimationResetRequested;

        ConfirmReset = ShowResetConfirmation;
        ConfirmResetAll = ShowResetAllConfirmation;
        SystemSection.Initialize(_session, _hotkeys, () => ConfirmResetAll(), checkUpdates);
        SystemSection.ResetRequested += OnSystemResetRequested;

        // Diagnostics: the flyout mirrors the engine's status event, while the
        // capsule and the source id refresh on the same one-second cadence the
        // old playback page used.
        Diagnostics.Initialize(_session, _engine);
        Diagnostics.GuideDismissed += OnDiagnosticsGuideDismissed;
        Diagnostics.ResetRequested += OnLyricsResetRequested;
        _engine.StatusChanged += OnEngineStatusChanged;
        SmtcGuideBannerText.Text = DiagnosticsText.SmtcGuideMessage;

        _songTimer = new DispatcherTimer(DispatcherPriority.Background, Dispatcher.CurrentDispatcher)
        {
            Interval = TimeSpan.FromSeconds(1),
        };
        _songTimer.Tick += OnSongTimerTick;

        _notificationTimer = new DispatcherTimer(DispatcherPriority.Background, Dispatcher.CurrentDispatcher)
        {
            Interval = TimeSpan.FromSeconds(2),
        };
        _notificationTimer.Tick += OnNotificationTimerTick;

        UpdateSaveStatus(_session.SaveStatus);
        UpdateFooter();
        UpdatePreviewButton();
        RefreshDiagnostics();
    }

    /// <summary>The live settings bridge used by the inspector sections.</summary>
    internal SettingsSession Session => _session;

    /// <summary>Display topology source; Task 8 binds it to the topology view.</summary>
    internal MonitorService Monitors => _monitors;

    /// <summary>Lyrics engine; the diagnostics flyout reads the current song from it.</summary>
    internal LyricEngine Engine => _engine;

    /// <summary>Global hotkey manager; Task 12 owns the hotkey editor.</summary>
    internal HotkeyManager Hotkeys => _hotkeys;

    /// <summary>
    /// Confirmation gate for a scope reset. Tests replace it to drive the reset
    /// without opening a modal window; the default shows the modal dialog.
    /// </summary>
    internal Func<SettingsScope, bool> ConfirmReset { get; set; }

    /// <summary>
    /// Confirmation gate for the global reset. The panel's maintenance button
    /// and the <c>[⋯]</c> menu share it so both paths show the same dialog.
    /// </summary>
    internal Func<bool> ConfirmResetAll { get; set; }

    /// <summary>Shows the window and brings it to the foreground without making it topmost.</summary>
    public void ShowOrActivate()
    {
        if (_disposed)
        {
            return;
        }

        if (!IsVisible)
        {
            Show();
        }

        if (WindowState == WindowState.Minimized)
        {
            WindowState = WindowState.Normal;
        }

        UpdatePreviewButton();
        Activate();
        BringToFront();
    }

    /// <summary>
    /// Tears the window down for app shutdown. Safe to call more than once and
    /// safe after the user already closed the window; it never hides.
    /// </summary>
    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        Cleanup();

        if (_closed)
        {
            return;
        }

        try
        {
            Close();
        }
        catch (InvalidOperationException ex)
        {
            // The window may already be tearing down on another path.
            AppLog.Warn($"Settings window could not be closed: {ex.Message}");
        }
    }

    /// <summary>Switches the inspector to one of the three sections (0-based).</summary>
    internal void SelectSection(int index) => InspectorTabs.SelectedIndex = index;

    /// <summary>
    /// Inspector width from design doc section 6: 380 px normally, shrinking to
    /// 340 px when the window is at its 900 px minimum.
    /// </summary>
    internal static double InspectorWidthFor(double windowWidth) => windowWidth <= 900 ? 340 : 380;

    /// <summary>Width of the inspector column currently applied to the layout.</summary>
    internal double InspectorColumnWidth => BodyGrid.ColumnDefinitions[2].Width.Value;

    /// <summary>Applies the responsive inspector width for a given window width.</summary>
    internal void ApplyInspectorWidth(double windowWidth)
    {
        BodyGrid.ColumnDefinitions[2].Width = new GridLength(InspectorWidthFor(windowWidth));
        RelayoutInspectorTabs();
    }

    /// <summary>
    /// HandyControl's TabPanel divides the TabControl's ActualWidth, which is one
    /// layout pass stale when the inspector width changes, so the equal-thirds
    /// fill would otherwise settle at the previous width. Re-measure the header
    /// panel once the new width has been committed.
    /// </summary>
    private void RelayoutInspectorTabs() =>
        Dispatcher.BeginInvoke(DispatcherPriority.Loaded, () =>
        {
            InspectorTabs.ApplyTemplate();
            if (InspectorTabs.Template?.FindName("PART_HeaderPanel", InspectorTabs) is FrameworkElement headerPanel)
            {
                headerPanel.InvalidateMeasure();
            }
        });

    /// <summary>Title of the panel that is currently visible in the inspector.</summary>
    internal string? VisibleSectionTitle => InspectorTabs.SelectedIndex switch
    {
        0 => AppearanceSection.SectionTitle,
        1 => AnimationSection.SectionTitle,
        2 => SystemSection.SectionTitle,
        _ => null,
    };

    /// <summary>
    /// Runs the scope reset after the confirmation gate. Shared by the section
    /// reset buttons and (in later tasks) the global menu entry.
    /// </summary>
    internal void RequestResetScope(SettingsScope scope)
    {
        if (_disposed)
        {
            return;
        }

        if (!ConfirmReset(scope))
        {
            return;
        }

        // Defaults have autostart off; clear the Run entry before the config
        // reload so the switch and the registry cannot disagree.
        if (scope == SettingsScope.System)
        {
            SystemPanel.ClearAutoStartEntry();
        }

        _session.ResetScope(scope);
        _session.Notify($"已恢复「{ScopeName(scope)}」默认设置");
    }

    internal static string ScopeName(SettingsScope scope) => scope switch
    {
        SettingsScope.Appearance => "外观",
        SettingsScope.Animation => "动效",
        SettingsScope.Layout => "布局",
        SettingsScope.System => "系统",
        SettingsScope.Lyrics => "歌词源",
        _ => scope.ToString(),
    };

    /// <summary>
    /// Applies the Windows light/dark theme before the first frame is painted.
    /// Doing it in Loaded would let the statically merged dark dictionary show
    /// for one frame on a light-theme system. <see cref="SystemThemeController.Attach"/>
    /// detaches first, so an extra call cannot subscribe twice. The same
    /// initialization subclasses the window procedure to restore a minimized
    /// window from a taskbar click.
    /// </summary>
    private void OnWindowSourceInitialized(object? sender, EventArgs e)
    {
        if (_disposed)
        {
            return;
        }

        var handle = new WindowInteropHelper(this).Handle;
        if (handle != IntPtr.Zero)
        {
            // HwndSource hooks never see the taskbar's SC_RESTORE because an
            // earlier WPF/WindowChrome layer consumes it, so subclass the
            // window procedure to intercept it before that layer runs.
            _windowProc = WindowProcHook;
            _originalWindowProc = NativeMethods.SetWindowLongPtr(
                handle,
                NativeMethods.GwlWndProc,
                Marshal.GetFunctionPointerForDelegate(_windowProc));
            if (_originalWindowProc == IntPtr.Zero)
            {
                _windowProc = null;
                AppLog.Warn("Settings window procedure could not be subclassed.");
            }
        }

        if (System.Windows.Application.Current is null)
        {
            return;
        }

        try
        {
            _theme.Attach(this);
        }
        catch (Exception ex)
        {
            // A theme failure must not stop the settings window from opening.
            AppLog.Warn($"System theme could not be attached: {ex.Message}");
        }
    }

    private IntPtr WindowProcHook(IntPtr hwnd, int msg, IntPtr wParam, IntPtr lParam)
    {
        if (msg == WmSysCommand && TryRestoreFromTaskbar(wParam.ToInt64()))
        {
            return IntPtr.Zero;
        }

        return NativeMethods.CallWindowProc(_originalWindowProc, hwnd, msg, wParam, lParam);
    }

    private void RestoreWindowProc()
    {
        if (_originalWindowProc == IntPtr.Zero)
        {
            return;
        }

        var handle = new WindowInteropHelper(this).Handle;
        if (handle != IntPtr.Zero)
        {
            NativeMethods.SetWindowLongPtr(handle, NativeMethods.GwlWndProc, _originalWindowProc);
        }

        _originalWindowProc = IntPtr.Zero;
        _windowProc = null;
    }

    /// <summary>
    /// Restores a minimized window on a taskbar click. DefWindowProc ignores
    /// SC_RESTORE for this window (the taskbar click leaves it minimized), so
    /// the message must be handled through the WPF restore path instead.
    /// </summary>
    internal bool TryRestoreFromTaskbar(long wParam)
    {
        if ((wParam & ScCommandMask) != ScRestore
            || WindowState != WindowState.Minimized)
        {
            return false;
        }

        WindowState = WindowState.Normal;
        ShowOrActivate();
        return true;
    }

    private void OnWindowLoaded(object sender, RoutedEventArgs e)
    {
        if (_disposed)
        {
            return;
        }

        ApplyInspectorWidth(ActualWidth);

        if (!ReferenceEquals(Stage.Config, _session.Current))
        {
            Stage.Config = _session.Current;
        }

        UpdatePreviewButton();

        if (!_songTimer.IsEnabled)
        {
            _songTimer.Start();
        }

        RefreshDiagnostics();
    }

    private void OnWindowClosing(object? sender, CancelEventArgs e)
    {
        RestoreWindowProc();
        _songTimer.Stop();
        _theme.Detach();
    }

    private void OnWindowSizeChanged(object sender, SizeChangedEventArgs e)
    {
        if (!IsInitialized)
        {
            return;
        }

        ApplyInspectorWidth(e.NewSize.Width);
    }

    private void OnWindowClosed(object? sender, EventArgs e)
    {
        _closed = true;
        _disposed = true;
        Cleanup();
    }

    private void Cleanup()
    {
        if (_cleanedUp)
        {
            return;
        }

        _cleanedUp = true;

        _session.Changed -= OnSessionChanged;
        _session.SaveStatusChanged -= OnSaveStatusChanged;
        _session.Notified -= OnNotified;
        _session.Dispose();

        _theme.Detach();

        _engine.StatusChanged -= OnEngineStatusChanged;
        _songTimer.Stop();
        _songTimer.Tick -= OnSongTimerTick;
        Diagnostics.GuideDismissed -= OnDiagnosticsGuideDismissed;
        Diagnostics.ResetRequested -= OnLyricsResetRequested;
        Diagnostics.Dispose();
        if (IsInitialized)
        {
            DiagnosticsPopup.IsOpen = false;
        }

        _notificationTimer.Stop();
        _notificationTimer.Tick -= OnNotificationTimerTick;
        if (IsInitialized)
        {
            NotificationHost.BeginAnimation(UIElement.OpacityProperty, null);
        }

        Stage.Dispose();
        LayoutBar.ResetRequested -= OnLayoutResetRequested;
        LayoutBar.Dispose();
        if (_materialCapabilities is not null)
        {
            _materialCapabilities.Changed -= OnMaterialCapabilitiesChanged;
        }

        AppearanceSection.ResetRequested -= OnAppearanceResetRequested;
        AppearanceSection.Dispose();
        AnimationSection.ResetRequested -= OnAnimationResetRequested;
        AnimationSection.Dispose();
        SystemSection.ResetRequested -= OnSystemResetRequested;
        SystemSection.Dispose();
        Topology.Dispose();
        _overlay.ClearIdleGlyphCache();
        _overlay.RequestMemoryReclaim("settings-closed");
        StopPreview();
    }

    private void OnMaterialCapabilitiesChanged(object? sender, EventArgs e)
    {
        if (_disposed || _materialCapabilities is null)
        {
            return;
        }

        AppearanceSection.SetMaterialCapabilities(_materialCapabilities.Current);
    }

    private void OnSessionChanged(AppConfig config)
    {
        if (_disposed)
        {
            return;
        }

        // Switching to an active material (or changing its strength) is also
        // the trigger for the lazy runtime probe while the settings window is
        // open: GetCapabilities runs it once when the cheap gates are open and
        // raises Changed when the capability set moves, which refreshes the
        // fallback hint through OnMaterialCapabilitiesChanged. A capable
        // machine therefore never shows the fallback hint just because no
        // lyric line has been prepared yet.
        _materialCapabilities?.GetCapabilities(MaterialCapabilityService.IsMaterialActive(config.Appearance));

        if (!ReferenceEquals(Stage.Config, config))
        {
            // The Config property setter rebuilds the stage when it is loaded.
            Stage.Config = config;
            return;
        }

        Stage.Refresh();
    }

    private void OnSaveStatusChanged(SaveStatus status) => UpdateSaveStatus(status);

    private void OnEngineStatusChanged(string status) => Dispatch(RefreshDiagnostics);

    private void OnSongTimerTick(object? sender, EventArgs e) => RefreshDiagnostics();

    /// <summary>
    /// Refreshes the capsule text and the flyout from the engine and updates the
    /// SMTC guide visibility. Runs once per second while the window is open and
    /// on every status change.
    /// </summary>
    private void RefreshDiagnostics()
    {
        if (_disposed || !IsInitialized)
        {
            return;
        }

        var sample = _engine.CurrentSample;
        if (sample is null)
        {
            _lastHadSample = false;
            _noSampleSince ??= DateTimeOffset.Now;
        }
        else
        {
            if (!_lastHadSample)
            {
                // A new playback episode may show the guide again after the
                // user dismissed it during the previous idle period.
                _guideDismissed = false;
            }

            _lastHadSample = true;
            _noSampleSince = null;
        }

        var status = _engine.Status;
        SongCapsuleText.Text = DiagnosticsText.CapsuleSummary(sample, status);
        Diagnostics.Refresh();
        UpdateSmtcGuide(sample, status);
    }

    private void UpdateSmtcGuide(PlaybackSample? sample, string status)
    {
        var waiting = _noSampleSince is { } since ? DateTimeOffset.Now - since : TimeSpan.Zero;
        var show = !_guideDismissed && DiagnosticsText.ShouldShowSmtcGuide(sample, status, waiting);

        SmtcGuideBanner.Visibility = show ? Visibility.Visible : Visibility.Collapsed;
        Diagnostics.SetGuideVisible(show);
    }

    private void OnTitleBarMouseLeftButtonDown(object sender, MouseButtonEventArgs e)
    {
        if (e.ChangedButton != MouseButton.Left || IsInteractiveSource(e.OriginalSource as DependencyObject))
        {
            return;
        }

        try { DragMove(); }
        catch (InvalidOperationException) { /* mouse released during drag */ }
    }

    internal static bool IsInteractiveSource(DependencyObject? source)
    {
        for (var current = source; current is not null; current = ParentOf(current))
        {
            if (current is WpfButtonBase or WpfTextBoxBase or Slider or WpfComboBox or WpfMenuItem)
            {
                return true;
            }
        }

        return false;
    }

    private static DependencyObject? ParentOf(DependencyObject current) =>
        current is Visual or Visual3D
            ? VisualTreeHelper.GetParent(current)
            : LogicalTreeHelper.GetParent(current);

    private void OnCapsuleClick(object sender, RoutedEventArgs e)
    {
        if (_disposed)
        {
            return;
        }

        RefreshDiagnostics();
        DiagnosticsPopup.IsOpen = !DiagnosticsPopup.IsOpen;
    }

    private void OnDismissSmtcGuideClick(object sender, RoutedEventArgs e) => DismissSmtcGuide();

    private void OnDiagnosticsGuideDismissed(object? sender, EventArgs e) => DismissSmtcGuide();

    private void DismissSmtcGuide()
    {
        if (_disposed || !IsInitialized)
        {
            return;
        }

        _guideDismissed = true;
        SmtcGuideBanner.Visibility = Visibility.Collapsed;
        Diagnostics.SetGuideVisible(false);
    }

    private void Dispatch(Action action)
    {
        if (_disposed || Dispatcher.HasShutdownStarted || Dispatcher.HasShutdownFinished)
        {
            return;
        }

        if (Dispatcher.CheckAccess())
        {
            action();
        }
        else
        {
            Dispatcher.BeginInvoke(DispatcherPriority.Background, action);
        }
    }

    private void UpdateSaveStatus(SaveStatus status)
    {
        if (!IsInitialized)
        {
            return;
        }

        var (text, token) = status switch
        {
            SaveStatus.Saving => ("正在保存…", "TextSecondary"),
            SaveStatus.Saved => ($"✓ 已自动保存 {DateTime.Now:HH:mm:ss}", "TextSecondary"),
            SaveStatus.Failed => (_session.SaveFailedDueToPermission
                ? "保存失败：没有写入权限"
                : "保存失败", "Danger"),
            _ => ("修改后自动保存", "TextSecondary"),
        };

        SaveStatusText.Text = text;
        SaveStatusText.SetResourceReference(WpfControl.ForegroundProperty, ThemeTokens.ResourceKey(token));
    }

    private void UpdateFooter()
    {
        if (!IsInitialized)
        {
            return;
        }

        var version = typeof(SettingsWindow).Assembly.GetName().Version?.ToString(3) ?? "2.0.0";
        FooterInfoText.Text = $"v{version} · .NET 10 · WPF · SMTC · {AppPaths.ConfigFile}";
        FooterInfoText.ToolTip = AppPaths.ConfigFile;
    }

    private void UpdatePreviewButton()
    {
        if (!IsInitialized)
        {
            return;
        }

        PreviewButton.Content = _overlay.IsPreviewVisible ? "停止预览" : "实时预览";
    }

    private void OnPreviewClick(object sender, RoutedEventArgs e)
    {
        if (_disposed)
        {
            return;
        }

        if (_overlay.IsPreviewVisible)
        {
            _overlay.StopPreview();
        }
        else
        {
            _overlay.ShowPreview(PreviewText, PreviewTranslation);
        }

        UpdatePreviewButton();
    }

    private void StopPreview()
    {
        // A XAML load failure can leave the generated fields unset; closing the
        // partially constructed window must not throw a second exception.
        if (!IsInitialized)
        {
            return;
        }

        PreviewButton.Content = "实时预览";
        _overlay.StopPreview();
    }

    private void OnNotified(string message, bool isError)
    {
        if (_disposed || !IsInitialized)
        {
            return;
        }

        // Inline footer notification: hc:Growl.Register needs a running
        // Application (ResourceHelper), which would couple the window tests to
        // the process-wide Application. The footer path is the documented
        // fallback and keeps a single code path.
        NotificationText.Text = message;
        NotificationDot.SetResourceReference(
            Border.BackgroundProperty,
            ThemeTokens.ResourceKey(isError ? "Danger" : "Success"));
        NotificationHost.BeginAnimation(UIElement.OpacityProperty, null);
        NotificationHost.Opacity = 1;

        _notificationTimer.Stop();
        _notificationTimer.Start();
    }

    private void OnNotificationTimerTick(object? sender, EventArgs e)
    {
        _notificationTimer.Stop();
        if (_disposed || !IsInitialized)
        {
            return;
        }

        var fade = new DoubleAnimation(0, TimeSpan.FromMilliseconds(300));
        fade.Completed += (_, _) =>
        {
            if (!_disposed && IsInitialized)
            {
                NotificationHost.Opacity = 0;
            }
        };
        NotificationHost.BeginAnimation(UIElement.OpacityProperty, fade);
    }

    private void OnAppearanceResetRequested(object? sender, EventArgs e) =>
        RequestResetScope(SettingsScope.Appearance);

    private void OnAnimationResetRequested(object? sender, EventArgs e) =>
        RequestResetScope(SettingsScope.Animation);

    private void OnSystemResetRequested(object? sender, EventArgs e) =>
        RequestResetScope(SettingsScope.System);

    private void OnLayoutResetRequested(object? sender, EventArgs e) =>
        RequestResetScope(SettingsScope.Layout);

    private void OnLyricsResetRequested(object? sender, EventArgs e) =>
        RequestResetScope(SettingsScope.Lyrics);

    private bool ShowResetConfirmation(SettingsScope scope) =>
        ShowConfirmation($"将只恢复「{ScopeName(scope)}」设置为默认值，确定继续吗？");

    private bool ShowResetAllConfirmation() =>
        ShowConfirmation("将恢复全部设置为默认值，确定继续吗？");

    private bool ShowConfirmation(string messageText)
    {
        var dialog = new Window
        {
            Title = "恢复默认设置",
            Owner = IsVisible ? this : null,
            WindowStartupLocation = IsVisible
                ? WindowStartupLocation.CenterOwner
                : WindowStartupLocation.CenterScreen,
            SizeToContent = SizeToContent.WidthAndHeight,
            ResizeMode = ResizeMode.NoResize,
            WindowStyle = WindowStyle.ToolWindow,
            ShowInTaskbar = false,
            MinWidth = 340,
        };

        var message = new TextBlock
        {
            Text = messageText,
            TextWrapping = TextWrapping.Wrap,
            FontSize = 13,
            Margin = new Thickness(0, 0, 0, 16),
        };

        var confirm = new WpfButton
        {
            Content = "确定",
            MinWidth = 72,
            Padding = new Thickness(12, 4, 12, 4),
        };

        var cancel = new WpfButton
        {
            Content = "取消",
            MinWidth = 72,
            Margin = new Thickness(8, 0, 0, 0),
            Padding = new Thickness(12, 4, 12, 4),
            IsDefault = true,
            IsCancel = true,
        };

        var buttons = new StackPanel
        {
            Orientation = WpfOrientation.Horizontal,
            HorizontalAlignment = System.Windows.HorizontalAlignment.Right,
        };
        buttons.Children.Add(confirm);
        buttons.Children.Add(cancel);

        var root = new StackPanel { Margin = new Thickness(20) };
        root.Children.Add(message);
        root.Children.Add(buttons);
        dialog.Content = root;

        dialog.SetResourceReference(WpfControl.BackgroundProperty, ThemeTokens.ResourceKey("PanelBackground"));
        dialog.SetResourceReference(WpfControl.ForegroundProperty, ThemeTokens.ResourceKey("TextPrimary"));
        confirm.SetResourceReference(WpfControl.ForegroundProperty, ThemeTokens.ResourceKey("Danger"));

        var confirmed = false;
        confirm.Click += (_, _) =>
        {
            confirmed = true;
            dialog.Close();
        };
        cancel.Click += (_, _) => dialog.Close();

        // Default focus stays on cancel; Enter cancels as well.
        dialog.Loaded += (_, _) => cancel.Focus();

        try
        {
            dialog.ShowDialog();
        }
        catch (Exception ex)
        {
            AppLog.Warn($"Reset confirmation could not be shown: {ex.Message}");
            return false;
        }

        return confirmed;
    }

    private void BringToFront()
    {
        var handle = new WindowInteropHelper(this).Handle;
        if (handle == IntPtr.Zero)
        {
            return;
        }

        // A global-hotkey/background process can be denied foreground rights.
        // Attach to the current foreground thread, raise the window above a
        // maximized app, then detach so no input state leaks.
        var foreground = NativeMethods.GetForegroundWindow();
        var foregroundThread = foreground == IntPtr.Zero
            ? 0
            : NativeMethods.GetWindowThreadProcessId(foreground, out _);
        var currentThread = NativeMethods.GetCurrentThreadId();
        var attached = foregroundThread != 0
            && foregroundThread != currentThread
            && NativeMethods.AttachThreadInput(currentThread, foregroundThread, true);

        try
        {
            NativeMethods.ShowWindow(handle, NativeMethods.SwRestore);
            NativeMethods.SetWindowPos(
                handle,
                NativeMethods.HwndTopmost,
                0,
                0,
                0,
                0,
                NativeMethods.SwpNoMove | NativeMethods.SwpNoSize | NativeMethods.SwpShowWindow);
            NativeMethods.SetWindowPos(
                handle,
                NativeMethods.HwndNoTopmost,
                0,
                0,
                0,
                0,
                NativeMethods.SwpNoMove | NativeMethods.SwpNoSize | NativeMethods.SwpShowWindow);
            NativeMethods.BringWindowToTop(handle);
            NativeMethods.SetForegroundWindow(handle);
            Activate();
        }
        finally
        {
            if (attached)
            {
                NativeMethods.AttachThreadInput(currentThread, foregroundThread, false);
            }
        }
    }

    private static class NativeMethods
    {
        internal const int SwRestore = 9;
        internal const int GwlWndProc = -4;
        internal static readonly IntPtr HwndTopmost = new(-1);
        internal static readonly IntPtr HwndNoTopmost = new(-2);
        internal const uint SwpNoMove = 0x0002;
        internal const uint SwpNoSize = 0x0001;
        internal const uint SwpShowWindow = 0x0040;

        internal delegate IntPtr WndProcDelegate(IntPtr hWnd, int msg, IntPtr wParam, IntPtr lParam);

        [DllImport("user32.dll", EntryPoint = "SetWindowLongPtrW")]
        internal static extern IntPtr SetWindowLongPtr(IntPtr hWnd, int index, IntPtr newProc);

        [DllImport("user32.dll")]
        internal static extern IntPtr CallWindowProc(
            IntPtr previousProc, IntPtr hWnd, int msg, IntPtr wParam, IntPtr lParam);

        [DllImport("user32.dll")]
        [return: MarshalAs(UnmanagedType.Bool)]
        internal static extern bool ShowWindow(IntPtr hWnd, int nCmdShow);

        [DllImport("user32.dll")]
        [return: MarshalAs(UnmanagedType.Bool)]
        internal static extern bool SetForegroundWindow(IntPtr hWnd);

        [DllImport("user32.dll")]
        internal static extern IntPtr GetForegroundWindow();

        [DllImport("user32.dll")]
        internal static extern uint GetWindowThreadProcessId(IntPtr hWnd, out uint processId);

        [DllImport("kernel32.dll")]
        internal static extern uint GetCurrentThreadId();

        [DllImport("user32.dll")]
        [return: MarshalAs(UnmanagedType.Bool)]
        internal static extern bool AttachThreadInput(uint idAttach, uint idAttachTo, bool attach);

        [DllImport("user32.dll")]
        [return: MarshalAs(UnmanagedType.Bool)]
        internal static extern bool SetWindowPos(
            IntPtr hWnd, IntPtr hWndInsertAfter, int x, int y, int cx, int cy, uint flags);

        [DllImport("user32.dll")]
        [return: MarshalAs(UnmanagedType.Bool)]
        internal static extern bool BringWindowToTop(IntPtr hWnd);
    }
}
