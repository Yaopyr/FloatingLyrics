using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Threading;
using FloatingLyrics.App.Configuration;
using FloatingLyrics.App.Engine;
using FloatingLyrics.App.Infrastructure;
using FloatingLyrics.App.Infrastructure.NeteaseMemory;
using FloatingLyrics.App.Overlay;
using FloatingLyrics.App.Overlay.Rendering;
using FloatingLyrics.App.Playback;
using FloatingLyrics.App.Settings;
using FloatingLyrics.App.Settings.Theme;
using FloatingLyrics.Core.Config;
using FloatingLyrics.Core.Lyrics;
using FloatingLyrics.Core.Materials;
using FloatingLyrics.Core.Lyrics.Arbitration;
using FloatingLyrics.Core.Lyrics.Providers.Netease;
using FloatingLyrics.Core.Lyrics.Providers.Qq;
using FloatingLyrics.Core.Playback;

namespace FloatingLyrics.App.Tests.Settings;

/// <summary>
/// The stage settings shell: construction with the real dependencies, the
/// three-section switch, the responsive inspector width, the scope reset
/// confirmation gate (including the panel button wiring), and the dispose
/// lifecycle. Every WPF body runs through <see cref="WpfTestHost"/> so the
/// process-wide <see cref="Application"/> and its resources live on one STA
/// thread; the fixture merges the token dictionary when absent and never
/// clears the merged dictionaries.
/// </summary>
public class SettingsWindowTests
{
    [StaFact]
    public void Constructor_WithRealDependencies_DoesNotThrow() => WpfTestHost.Run(() =>
    {
        using var fixture = new WindowFixture();
        using var window = fixture.CreateWindow();

        Assert.Equal("浮动歌词设置", window.Title);
        Assert.NotNull(window.Session);
        Assert.Same(fixture.Config.Current, window.Session.Current);
    });

    [StaFact]
    public void MaterialFallbackHint_FollowsTheInjectedCapabilityService() => WpfTestHost.Run(() =>
    {
        var readyEnvironment = new MaterialEnvironment(
            Windows11: true,
            TransparencyEffectsEnabled: true,
            HighContrastEnabled: false,
            PowerSaverEnabled: false,
            SelfExtractReady: true);
        var readyProbe = new MaterialRuntimeProbe(
            Win2DActivationReady: true,
            CanvasDeviceReady: true,
            GlassCompositorAvailable: true);
        using var capabilities = new MaterialCapabilityService(() => readyEnvironment, () => readyProbe, (_, _) => { });
        Assert.True(capabilities.GetCapabilities(materialActive: true).CanUseRealGlass);

        using var fixture = new WindowFixture(capabilities);
        fixture.Config.Update(config =>
        {
            config.Appearance.Material = GlyphMaterial.Acrylic;
            config.Appearance.MaterialStrength = 0.7;
        });
        using var window = fixture.CreateWindow();

        // The settings window receives the real capability service: with glass
        // available an active material shows no fallback hint, and a runtime
        // failure reported by the service immediately reveals it.
        Assert.Equal(Visibility.Collapsed, window.AppearanceSection.MaterialFallbackHint.Visibility);

        capabilities.ReportGlassFailure("creating the glass presenter", new InvalidOperationException("boom"));

        Assert.Equal(Visibility.Visible, window.AppearanceSection.MaterialFallbackHint.Visibility);
    });

    [StaFact]
    public void MaterialFallbackHint_CapableMachine_ProbesLazilyInsteadOfShowingAFalseFallback() => WpfTestHost.Run(() =>
    {
        var readyEnvironment = new MaterialEnvironment(
            Windows11: true,
            TransparencyEffectsEnabled: true,
            HighContrastEnabled: false,
            PowerSaverEnabled: false,
            SelfExtractReady: true);
        var readyProbe = new MaterialRuntimeProbe(
            Win2DActivationReady: true,
            CanvasDeviceReady: true,
            GlassCompositorAvailable: true);
        var probes = 0;
        using var capabilities = new MaterialCapabilityService(
            () => readyEnvironment,
            () =>
            {
                probes++;
                return readyProbe;
            },
            (_, _) => { });
        using var fixture = new WindowFixture(capabilities);

        // Standard at open: the runtime probe has not run and there is no hint.
        using var window = fixture.CreateWindow();
        Assert.Equal(0, probes);
        Assert.Equal(Visibility.Collapsed, window.AppearanceSection.MaterialFallbackHint.Visibility);

        // Selecting an active material in the settings window triggers the
        // lazy probe. On a capable machine the hint must stay hidden even
        // though no lyric line has been prepared yet (the old false positive).
        window.AppearanceSection.MaterialBox.SelectedValue = GlyphMaterial.Acrylic;
        Assert.Equal(1, probes);
        Assert.Equal(Visibility.Collapsed, window.AppearanceSection.MaterialFallbackHint.Visibility);

        // A real runtime failure still shows the hint immediately.
        capabilities.ReportGlassFailure("creating the glass presenter", new InvalidOperationException("boom"));
        Assert.Equal(Visibility.Visible, window.AppearanceSection.MaterialFallbackHint.Visibility);
    });

    [StaFact]
    public void MaterialFallbackHint_ActiveMaterialAtOpen_ProbesBeforeShowingAnyHint() => WpfTestHost.Run(() =>
    {
        var readyEnvironment = new MaterialEnvironment(
            Windows11: true,
            TransparencyEffectsEnabled: true,
            HighContrastEnabled: false,
            PowerSaverEnabled: false,
            SelfExtractReady: true);
        var readyProbe = new MaterialRuntimeProbe(
            Win2DActivationReady: true,
            CanvasDeviceReady: true,
            GlassCompositorAvailable: true);
        var probes = 0;
        using var capabilities = new MaterialCapabilityService(
            () => readyEnvironment,
            () =>
            {
                probes++;
                return readyProbe;
            },
            (_, _) => { });
        using var fixture = new WindowFixture(capabilities);
        fixture.Config.Update(config =>
        {
            config.Appearance.Material = GlyphMaterial.Acrylic;
            config.Appearance.MaterialStrength = 0.7;
        });

        // The window is created for an already-active material: it asks for the
        // capabilities with materialActive=true, which runs the probe once and
        // keeps the hint hidden on a capable machine.
        using var window = fixture.CreateWindow();
        Assert.Equal(1, probes);
        Assert.Equal(Visibility.Collapsed, window.AppearanceSection.MaterialFallbackHint.Visibility);
    });

    [StaFact]
    public void CoverTint_IsWiredToTheStageThroughAPaletteSource() => WpfTestHost.Run(() =>
    {
        using var fixture = new WindowFixture();
        using var window = fixture.CreateWindow();

        // The stage follows the engine's live palette source; it starts empty
        // so the preview shows the demo palette while nothing is playing.
        var source = window.Stage.CoverPaletteSource;
        Assert.NotNull(source);
        Assert.Same(fixture.Engine.CoverPaletteSource, source);
        Assert.Null(source!.Current);
        Assert.False(fixture.Config.Current.Appearance.CoverTint);

        window.AppearanceSection.CoverTintToggle.IsChecked = true;

        Assert.True(fixture.Config.Current.Appearance.CoverTint);
    });

    [StaFact]
    public void SwitchingSections_ShowsPanelsInOrder() => WpfTestHost.Run(() =>
    {
        using var fixture = new WindowFixture();
        using var window = fixture.CreateWindow();

        var titles = new List<string?>();
        for (var index = 0; index < 3; index++)
        {
            window.SelectSection(index);
            titles.Add(window.VisibleSectionTitle);
        }

        Assert.Equal(new[] { "外观", "动效", "系统" }, titles);
    });

    [Theory]
    [InlineData(899, 340)]
    [InlineData(900, 340)]
    [InlineData(901, 380)]
    [InlineData(1200, 380)]
    public void InspectorWidthFor_ShrinksAtTheMinimumWindowWidth(double windowWidth, double expected) =>
        Assert.Equal(expected, SettingsWindow.InspectorWidthFor(windowWidth));

    /// <summary>
    /// Drives the actual inspector column, not just the pure width computation:
    /// a wrong grid reference would throw here instead of silently leaving the
    /// column at 380.
    /// </summary>
    [StaFact]
    public void InspectorColumnWidth_FollowsTheWindowWidth() => WpfTestHost.Run(() =>
    {
        using var fixture = new WindowFixture();
        using var window = fixture.CreateWindow();

        window.ApplyInspectorWidth(900);
        Assert.Equal(340, window.InspectorColumnWidth);

        window.ApplyInspectorWidth(1000);
        Assert.Equal(380, window.InspectorColumnWidth);
    });

    [StaFact]
    public void ConfirmingScopeReset_RestoresOnlyThatScope() => WpfTestHost.Run(() =>
    {
        using var fixture = new WindowFixture();
        using var window = fixture.CreateWindow();
        var config = fixture.Config;

        config.Update(current =>
        {
            current.Appearance.FontSize = 40;
            current.Appearance.GlowStrength = 0.1;
            current.Animation.SpeedMultiplier = 1.5;
            current.Layout.MaxVisibleLines = 4;
            current.Lyrics.SyncOffsetSeconds = 2.5;
            current.Lyrics.ShowTranslation = true;
            current.System.AutoStart = true;
        });

        var defaults = AppConfig.CreateDefault();
        window.ConfirmReset = _ => true;
        window.RequestResetScope(SettingsScope.Appearance);

        Assert.Equal(defaults.Appearance.FontSize, config.Current.Appearance.FontSize);
        Assert.Equal(defaults.Appearance.GlowStrength, config.Current.Appearance.GlowStrength);
        Assert.Equal(defaults.Lyrics.ShowTranslation, config.Current.Lyrics.ShowTranslation);

        // The other scopes must survive untouched.
        Assert.Equal(1.5, config.Current.Animation.SpeedMultiplier);
        Assert.Equal(4, config.Current.Layout.MaxVisibleLines);
        Assert.Equal(2.5, config.Current.Lyrics.SyncOffsetSeconds);
        Assert.True(config.Current.System.AutoStart);
    });

    /// <summary>
    /// Tasks 9/11/12 rely on the panel button raising the reset request and the
    /// window mapping it to the right scope, so this test drives the real button
    /// instead of the window helper.
    /// </summary>
    [StaFact]
    public void PanelResetButton_RunsConfirmationAndResetsTheMatchingScope() => WpfTestHost.Run(() =>
    {
        using var fixture = new WindowFixture();
        using var window = fixture.CreateWindow();
        var config = fixture.Config;

        config.Update(current => current.Appearance.FontSize = 40);

        var confirmedScopes = new List<SettingsScope>();
        window.ConfirmReset = scope =>
        {
            confirmedScopes.Add(scope);
            return true;
        };

        window.AppearanceSection.ResetButton.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));

        Assert.Equal(new[] { SettingsScope.Appearance }, confirmedScopes);
        Assert.Equal(
            AppConfig.CreateDefault().Appearance.FontSize,
            config.Current.Appearance.FontSize);
    });

    /// <summary>
    /// The window must hand its check-updates callback to the system panel, so
    /// a manual check started from the panel resolves through the injected
    /// delegate (the fixture supplies an up-to-date stub).
    /// </summary>
    [StaFact]
    public void SystemSection_CheckUpdates_UsesTheWindowCallback() => WpfTestHost.Run(() =>
    {
        using var fixture = new WindowFixture();
        using var window = fixture.CreateWindow();

        window.SystemSection.CheckUpdatesAsync().GetAwaiter().GetResult();

        Assert.Equal("已是最新版本", window.SystemSection.UpdateStatusText.Text);
    });

    /// <summary>
    /// Design doc section 14/D7 has five scopes; the 歌词源 scope lives in the
    /// diagnostics flyout and must run the same confirmation path.
    /// </summary>
    [StaFact]
    public void FlyoutResetButton_ResetsTheLyricsScopeAfterConfirmation() => WpfTestHost.Run(() =>
    {
        using var fixture = new WindowFixture();
        using var window = fixture.CreateWindow();
        var config = fixture.Config;

        config.Update(current => current.Lyrics.SyncOffsetSeconds = 2.5);

        var confirmedScopes = new List<SettingsScope>();
        window.ConfirmReset = scope =>
        {
            confirmedScopes.Add(scope);
            return true;
        };

        window.Diagnostics.ResetButton.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));

        Assert.Equal(new[] { SettingsScope.Lyrics }, confirmedScopes);
        Assert.Equal(
            AppConfig.CreateDefault().Lyrics.SyncOffsetSeconds,
            config.Current.Lyrics.SyncOffsetSeconds);
    });

    [StaFact]
    public void CancellingScopeReset_LeavesConfigurationUntouched() => WpfTestHost.Run(() =>
    {
        using var fixture = new WindowFixture();
        using var window = fixture.CreateWindow();
        var config = fixture.Config;
        config.Update(current => current.Appearance.FontSize = 40);

        var confirmations = 0;
        window.ConfirmReset = _ =>
        {
            confirmations++;
            return false;
        };

        window.RequestResetScope(SettingsScope.Appearance);

        Assert.Equal(1, confirmations);
        Assert.Equal(40, config.Current.Appearance.FontSize);
    });

    [StaFact]
    public void SaveFailure_ShowsPermissionReason()
    {
        WpfTestHost.Run(() =>
        {
            using var fixture = new WindowFixture();
            using var window = fixture.CreateWindow();

            window.Session.OnSaveFailed(new UnauthorizedAccessException());

            Assert.Equal("保存失败：没有写入权限", window.SaveStatusText.Text);
        });
    }

    [StaFact]
    public void Dispose_ThenShowOrActivate_DoesNotThrow() => WpfTestHost.Run(() =>
    {
        using var fixture = new WindowFixture();
        var window = fixture.CreateWindow();

        window.Dispose();
        window.Dispose();
        window.ShowOrActivate();
    });

    /// <summary>
    /// The top-bar capsule is driven by the engine's current sample and status;
    /// with no playback it must show the placeholder plus the waiting status.
    /// </summary>
    [StaFact]
    public void Capsule_WithoutPlayback_ShowsTheWaitingSummary() => WpfTestHost.Run(() =>
    {
        using var fixture = new WindowFixture();
        using var window = fixture.CreateWindow();

        Assert.Contains("未检测到正在播放的歌曲", window.SongCapsuleText.Text);
        Assert.Contains("等待音乐播放", window.SongCapsuleText.Text);
    });

    /// <summary>
    /// The flyout's sync offset writes through the session: editing the numeric
    /// box must land in the shared configuration, not only in the control.
    /// </summary>
    [StaFact]
    public void FlyoutSyncOffset_WritesThroughTheSession() => WpfTestHost.Run(() =>
    {
        using var fixture = new WindowFixture();
        using var window = fixture.CreateWindow();

        window.Diagnostics.SyncOffsetBox.Value = 2.0;

        Assert.Equal(2.0, fixture.Config.Current.Lyrics.SyncOffsetSeconds);
    });

    /// <summary>
    /// Design doc section 7 item 57: the loading indicator is visible only while
    /// the engine reports the in-progress match status.
    /// </summary>
    [StaFact]
    public void Flyout_ShowsLoadingIndicator_WhileMatching() => WpfTestHost.Run(() =>
    {
        using var fixture = new WindowFixture();
        using var window = fixture.CreateWindow();

        window.Diagnostics.RenderStatus("匹配歌曲…");
        Assert.Equal(Visibility.Visible, window.Diagnostics.StatusLoading.Visibility);
        Assert.True(window.Diagnostics.StatusLoading.IsRunning);

        window.Diagnostics.RenderStatus("歌词已加载");
        Assert.Equal(Visibility.Collapsed, window.Diagnostics.StatusLoading.Visibility);
        Assert.False(window.Diagnostics.StatusLoading.IsRunning);
    });

    /// <summary>
    /// The diagnostics flyout renders the four playback rows from the sample
    /// snapshot: clock source, raw timeline, memory read state and CanSeek.
    /// </summary>
    [StaFact]
    public void FlyoutDiagnostics_RenderFromSampleSnapshot() => WpfTestHost.Run(() =>
    {
        using var fixture = new WindowFixture();
        using var window = fixture.CreateWindow();

        var updated = new DateTimeOffset(2026, 12, 31, 9, 5, 7, TimeSpan.FromHours(8));
        var sample = new PlaybackSample(
            "晴天",
            "周杰伦",
            TimeSpan.FromMinutes(4),
            TimeSpan.FromSeconds(73.25),
            IsPlaying: true,
            updated,
            "netease",
            default,
            Source: ClockSource.NetEaseMemory,
            MemoryDiagnostics: new MemoryClockDiagnostics(true, NeteaseMemoryStatus.Hit, null),
            SmtcPosition: TimeSpan.FromSeconds(73.25),
            SmtcDuration: TimeSpan.FromMinutes(4),
            SmtcLastUpdated: updated);

        window.Diagnostics.RenderDiagnostics(sample);

        Assert.Equal("内存时钟", window.Diagnostics.ClockSourceText.Text);
        Assert.Equal("Position 1:13.250 · Duration 4:00.000 · LastUpdatedTime 09:05:07", window.Diagnostics.TimelineText.Text);
        Assert.Equal("已命中", window.Diagnostics.MemoryReadText.Text);
        Assert.Equal("false", window.Diagnostics.CanSeekText.Text);
    });

    /// <summary>
    /// The raw timeline row always reads the SMTC capture: when the memory clock
    /// wins the verdict, the row still shows the NetEase 0/0 SMTC timeline and
    /// its LastUpdatedTime, not the memory snapshot's position and duration.
    /// </summary>
    [StaFact]
    public void FlyoutDiagnostics_MemoryWon_VerdictRowKeepsRawSmtcTimeline() => WpfTestHost.Run(() =>
    {
        using var fixture = new WindowFixture();
        using var window = fixture.CreateWindow();

        var updated = new DateTimeOffset(2026, 12, 31, 9, 5, 7, TimeSpan.FromHours(8));
        var sample = new PlaybackSample(
            "晴天",
            "周杰伦",
            TimeSpan.FromMinutes(4),
            TimeSpan.FromSeconds(73.25),
            IsPlaying: true,
            updated,
            "netease",
            default,
            Source: ClockSource.NetEaseMemory,
            MemoryDiagnostics: new MemoryClockDiagnostics(true, NeteaseMemoryStatus.Hit, null),
            SmtcPosition: TimeSpan.Zero,
            SmtcDuration: TimeSpan.Zero,
            SmtcLastUpdated: updated);

        window.Diagnostics.RenderDiagnostics(sample);

        Assert.Equal("Position 0:00.000 · Duration 0:00.000 · LastUpdatedTime 09:05:07", window.Diagnostics.TimelineText.Text);
    });

    [StaFact]
    public void FlyoutDiagnostics_WithoutSample_ShowsNeutralDefaults() => WpfTestHost.Run(() =>
    {
        using var fixture = new WindowFixture();
        using var window = fixture.CreateWindow();

        fixture.Config.Update(config => config.System.NeteaseMemoryClock = false);
        window.Diagnostics.RenderDiagnostics(null);

        Assert.Equal("无进度", window.Diagnostics.ClockSourceText.Text);
        Assert.Equal("Position 0:00.000 · Duration 0:00.000 · LastUpdatedTime —", window.Diagnostics.TimelineText.Text);
        Assert.Equal("未启用", window.Diagnostics.MemoryReadText.Text);
        Assert.Equal("false", window.Diagnostics.CanSeekText.Text);
    });

    [StaFact]
    public void TitleBarSource_IgnoresInteractiveControls() => WpfTestHost.Run(() =>
    {
        Assert.True(SettingsWindow.IsInteractiveSource(new Button()));
        Assert.True(SettingsWindow.IsInteractiveSource(new TextBox()));
        Assert.True(SettingsWindow.IsInteractiveSource(new Slider()));
        Assert.True(SettingsWindow.IsInteractiveSource(new ComboBox()));
        Assert.False(SettingsWindow.IsInteractiveSource(new TextBlock()));
        // Inline content is not a Visual; the parent walk must not throw.
        Assert.False(SettingsWindow.IsInteractiveSource(new Run("title")));
    });

    /// <summary>
    /// A real taskbar click on a minimized settings window sends WM_SYSCOMMAND
    /// with SC_RESTORE, which DefWindowProc ignores for this window; the hook
    /// must restore through the WPF path instead.
    /// </summary>
    [StaFact]
    public void TryRestoreFromTaskbar_RestoresAMinimizedWindow() => WpfTestHost.Run(() =>
    {
        using var fixture = new WindowFixture();
        using var window = fixture.CreateWindow();
        window.WindowStartupLocation = WindowStartupLocation.Manual;
        window.ShowInTaskbar = false;
        window.ShowActivated = false;
        window.Left = -20000;
        window.Top = -20000;
        window.Show();
        try
        {
            window.WindowState = WindowState.Minimized;
            PumpDispatcher(window.Dispatcher);
            Assert.Equal(WindowState.Minimized, window.WindowState);

            var handled = window.TryRestoreFromTaskbar(0xF120);

            Assert.True(handled);
            Assert.Equal(WindowState.Normal, window.WindowState);
        }
        finally
        {
            window.Close();
        }
    });

    [StaFact]
    public void TryRestoreFromTaskbar_IgnoresOtherCommands() => WpfTestHost.Run(() =>
    {
        using var fixture = new WindowFixture();
        using var window = fixture.CreateWindow();

        Assert.False(window.TryRestoreFromTaskbar(0xF020));
    });

    /// <summary>
    /// The taskbar's SC_RESTORE must restore the window through the real
    /// message path (the window procedure subclass), not only through the
    /// extracted helper.
    /// </summary>
    [StaFact]
    public void SysCommandScRestore_RestoresThroughTheWindowProcedure() => WpfTestHost.Run(() =>
    {
        using var fixture = new WindowFixture();
        using var window = fixture.CreateWindow();
        window.WindowStartupLocation = WindowStartupLocation.Manual;
        window.ShowInTaskbar = false;
        window.ShowActivated = false;
        window.Left = -20000;
        window.Top = -20000;
        window.Show();
        try
        {
            window.WindowState = WindowState.Minimized;
            PumpDispatcher(window.Dispatcher);
            Assert.Equal(WindowState.Minimized, window.WindowState);

            var handle = new System.Windows.Interop.WindowInteropHelper(window).Handle;
            NativeMethods.SendMessage(handle, 0x0112, (IntPtr)0xF120, IntPtr.Zero);
            PumpDispatcher(window.Dispatcher);

            Assert.Equal(WindowState.Normal, window.WindowState);
        }
        finally
        {
            window.Close();
        }
    });

    [StaFact]
    public void InspectorTabs_AreThreeEqualThirdsWithoutOverflow() => WpfTestHost.Run(() =>
    {
        using var fixture = new WindowFixture();
        using var window = fixture.CreateWindow();

        Assert.Equal(3, window.InspectorTabs.Items.Count);
        Assert.True(window.InspectorTabs.IsTabFillEnabled);
        Assert.False(window.InspectorTabs.ShowOverflowButton);
    });

    /// <summary>
    /// HandyControl's TabPanel divides the TabControl's ActualWidth while it is
    /// still the previous width during a resize, so the fill widths settle one
    /// layout pass late. Drives real layout at both inspector widths to prove
    /// the three tabs fill the inspector after the width changes.
    /// </summary>
    [StaFact]
    public void InspectorTabs_FillTheInspectorAfterResize() => WpfTestHost.Run(() =>
    {
        using var fixture = new WindowFixture();
        using var window = fixture.CreateWindow();

        // The real app merges HandyControl's theme in App.xaml; without it the
        // TabControl falls back to the native template and this test is moot.
        window.Resources.MergedDictionaries.Add(new HandyControl.Themes.Theme());
        window.WindowStartupLocation = WindowStartupLocation.Manual;
        window.ShowInTaskbar = false;
        window.ShowActivated = false;
        window.Left = -20000;
        window.Top = -20000;
        window.Show();

        try
        {
            PumpDispatcher(window.Dispatcher);
            AssertTabsFillInspector(window, expectedInspectorWidth: 380);

            window.ApplyInspectorWidth(900);
            PumpDispatcher(window.Dispatcher);
            AssertTabsFillInspector(window, expectedInspectorWidth: 340);
        }
        finally
        {
            window.Close();
        }
    });

    private static void PumpDispatcher(Dispatcher dispatcher) =>
        dispatcher.Invoke(() => { }, DispatcherPriority.ApplicationIdle);

    private static void AssertTabsFillInspector(SettingsWindow window, double expectedInspectorWidth)
    {
        Assert.Equal(expectedInspectorWidth, window.InspectorColumnWidth);
        Assert.InRange(
            window.InspectorTabs.ActualWidth,
            expectedInspectorWidth - 1,
            expectedInspectorWidth + 1);

        var tabs = window.InspectorTabs.Items.Cast<TabItem>().ToArray();
        Assert.Equal(3, tabs.Length);

        // HandyControl divides (ActualWidth + count) across the tabs; allow one
        // device-independent unit for its integer/DPI rounding.
        var third = (expectedInspectorWidth + tabs.Length) / tabs.Length;
        Assert.All(tabs, tab => Assert.InRange(tab.ActualWidth, third - 1, third + 1));
    }

    private sealed class WindowFixture : IDisposable
    {
        private readonly TempWorkspace _workspace = new();
        private readonly SmtcSessionHub _hub = new();
        private readonly MaterialCapabilityService? _materialCapabilities;

        public WindowFixture(MaterialCapabilityService? materialCapabilities = null)
        {
            _materialCapabilities = materialCapabilities;
            EnsureApplication();
            Config = new ConfigService(new ConfigStore(_workspace.ConfigPath), Dispatcher.CurrentDispatcher);
            Monitors = new MonitorService();
            Overlay = new OverlayManager(Monitors, new GlyphBitmapCache(), Config);
            Hotkeys = new HotkeyManager();

            // Task 13 makes the engine a required dependency. It is never started,
            // so it never polls SMTC or hits the network; constructing it only
            // gives the window a live CurrentSample/Status/StatusChanged source.
            var lyrics = new LyricCacheStore(_workspace.LyricsDirectory);
            Providers = new List<ILyricsProvider>
            {
                new NeteaseLyricsProvider(lyrics, _workspace.SongMatchesPath),
                new QqLyricsProvider(),
            };
            var resolver = new LyricsResolver(Providers);
            Engine = new LyricEngine(
                _hub.CreateView(followAnyPlayer: false),
                resolver,
                new LyricScheduler(),
                Overlay,
                Config);
        }

        public ConfigService Config { get; }

        public MonitorService Monitors { get; }

        public OverlayManager Overlay { get; }

        public HotkeyManager Hotkeys { get; }

        public IReadOnlyList<ILyricsProvider> Providers { get; }

        public LyricEngine Engine { get; }

        public SettingsWindow CreateWindow() =>
            new(Config, Overlay, Monitors, Engine, Hotkeys,
                () => Task.FromResult(new UpdateCheckResult(
                    UpdateCheckStatus.UpToDate,
                    null,
                    null)),
                _materialCapabilities);

        public void Dispose()
        {
            Engine.Dispose();
            _hub.DisposeAsync().AsTask().GetAwaiter().GetResult();
            foreach (var provider in Providers)
            {
                (provider as IDisposable)?.Dispose();
            }

            Hotkeys.Dispose();
            Overlay.Dispose();
            Monitors.Dispose();
            Config.Dispose();
            _workspace.Dispose();
        }

        /// <summary>
        /// The shared host owns the process-wide <see cref="Application"/>; this
        /// only merges the token dictionary when another test cleared it. It
        /// never clears the merged dictionaries.
        /// </summary>
        private static void EnsureApplication()
        {
            var application = System.Windows.Application.Current
                ?? throw new InvalidOperationException("SettingsWindowTests must run through WpfTestHost.");
            var dictionaries = application.Resources.MergedDictionaries;
            if (!dictionaries.Any(IsTokenDictionary))
            {
                dictionaries.Add(SystemThemeController.CreateTokenDictionary(isDark: true));
            }
        }

        private static bool IsTokenDictionary(ResourceDictionary dictionary)
        {
            var source = dictionary.Source?.OriginalString;
            return source is not null
                && (source.EndsWith("ThemeDictionary.Dark.xaml", StringComparison.OrdinalIgnoreCase)
                    || source.EndsWith("ThemeDictionary.Light.xaml", StringComparison.OrdinalIgnoreCase));
        }
    }

    private static class NativeMethods
    {
        [DllImport("user32.dll")]
        internal static extern IntPtr SendMessage(
            IntPtr hWnd, uint msg, IntPtr wParam, IntPtr lParam);
    }

    private sealed class TempWorkspace : IDisposable
    {
        public TempWorkspace()
        {
            Root = Path.Combine(Path.GetTempPath(), "FloatingLyrics.SettingsWindowTests", Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(Root);
            ConfigPath = Path.Combine(Root, "config.json");
            LyricsDirectory = Path.Combine(Root, "lyrics");
            SongMatchesPath = Path.Combine(Root, "song-matches.json");
        }

        public string Root { get; }

        public string ConfigPath { get; }

        public string LyricsDirectory { get; }

        public string SongMatchesPath { get; }

        public void Dispose()
        {
            try
            {
                Directory.Delete(Root, recursive: true);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                // A locked temp file must not fail the test.
            }
        }
    }
}
