using System;
using System.IO;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Threading;
using FloatingLyrics.App.Configuration;
using FloatingLyrics.App.Infrastructure;
using FloatingLyrics.App.Settings;
using FloatingLyrics.App.Settings.Panels;
using FloatingLyrics.Core.Config;
using FloatingLyrics.Core.Updates;

namespace FloatingLyrics.App.Tests.Settings;

public class SystemPanelTests
{
    [StaFact]
    public void Layout_UsesCardStyleAndScrollGutter() => WpfTestHost.Run(() =>
    {
        var panel = new SystemPanel();

        Assert.Equal("系统", panel.SectionTitle);
        Assert.Equal(8, panel.RootGrid.Margin.Right);
        Assert.Equal(new Thickness(0, 0, 10, 0), panel.ScrollHost.Padding);
        Assert.IsType<Style>(panel.FindResource("GroupCardStyle"));
    });

    [StaFact]
    public void CheckUpdates_ShowsUpToDate() => WpfTestHost.Run(() =>
    {
        using var fixture = new SystemPanelFixture(
            () => Task.FromResult(new UpdateCheckResult(UpdateCheckStatus.UpToDate, null, null)));

        fixture.Panel.CheckUpdatesAsync().GetAwaiter().GetResult();

        Assert.Equal("已是最新版本", fixture.Panel.UpdateStatusText.Text);
        Assert.Equal(Visibility.Collapsed, fixture.Panel.OpenReleaseButton.Visibility);
        Assert.True(fixture.Panel.CheckUpdatesButton.IsEnabled);
    });

    [StaFact]
    public void CheckUpdates_AvailableShowsReleaseLink() => WpfTestHost.Run(() =>
    {
        UpdateVersion.TryParse("2.4.0", out var version);
        var info = new UpdateInfo(
            version,
            "v2.4.0",
            "https://github.com/Yaopyr/FloatingLyrics/releases/tag/v2.4.0",
            null);
        using var fixture = new SystemPanelFixture(
            () => Task.FromResult(new UpdateCheckResult(
                UpdateCheckStatus.UpdateAvailable,
                info,
                null)));

        fixture.Panel.CheckUpdatesAsync().GetAwaiter().GetResult();

        Assert.Contains("v2.4.0", fixture.Panel.UpdateStatusText.Text);
        Assert.Equal(Visibility.Visible, fixture.Panel.OpenReleaseButton.Visibility);
    });

    [StaFact]
    public void CheckUpdates_FailureShowsReason() => WpfTestHost.Run(() =>
    {
        using var fixture = new SystemPanelFixture(
            () => Task.FromResult(new UpdateCheckResult(
                UpdateCheckStatus.Failed,
                null,
                "无法连接到 GitHub")));

        fixture.Panel.CheckUpdatesAsync().GetAwaiter().GetResult();

        Assert.Equal("检查失败：无法连接到 GitHub", fixture.Panel.UpdateStatusText.Text);
    });

    /// <summary>
    /// A callback that throws outside the service's own error handling must not
    /// leave the status stuck at "正在检查…"; it falls back to a visible failure.
    /// </summary>
    [StaFact]
    public void CheckUpdates_ThrowingCallback_ShowsFallbackFailure() => WpfTestHost.Run(() =>
    {
        using var fixture = new SystemPanelFixture(
            () => throw new InvalidOperationException("boom"));

        fixture.Panel.CheckUpdatesAsync().GetAwaiter().GetResult();

        Assert.Equal("检查失败：无法完成检查", fixture.Panel.UpdateStatusText.Text);
        Assert.True(fixture.Panel.CheckUpdatesButton.IsEnabled);
    });

    [StaFact]
    public void ApplyUpdateResult_AfterDispose_DoesNotTouchControls() => WpfTestHost.Run(() =>
    {
        using var fixture = new SystemPanelFixture(
            () => Task.FromResult(new UpdateCheckResult(UpdateCheckStatus.UpToDate, null, null)));
        fixture.Panel.Dispose();

        fixture.Panel.ApplyUpdateResult(
            new UpdateCheckResult(UpdateCheckStatus.Failed, null, "x"));

        Assert.Equal(string.Empty, fixture.Panel.UpdateStatusText.Text);
    });

    [StaFact]
    public void About_ShowsRepositoryLink() => WpfTestHost.Run(() =>
    {
        using var fixture = new SystemPanelFixture(
            () => Task.FromResult(new UpdateCheckResult(UpdateCheckStatus.UpToDate, null, null)));

        Assert.Equal(AboutInfo.RepositoryUrl, fixture.Panel.RepositoryButton.Content);
    });

    [StaFact]
    public void MemoryClockSwitch_OnByDefault() => WpfTestHost.Run(() =>
    {
        using var fixture = new SystemPanelFixture(
            () => Task.FromResult(new UpdateCheckResult(UpdateCheckStatus.UpToDate, null, null)));

        Assert.True(fixture.Panel.NeteaseMemoryClockToggle.IsChecked);
        Assert.True(fixture.Session.Current.System.NeteaseMemoryClock);
    });

    [StaFact]
    public void MemoryClockSwitch_ToggleOff_PersistsToConfig() => WpfTestHost.Run(() =>
    {
        using var fixture = new SystemPanelFixture(
            () => Task.FromResult(new UpdateCheckResult(UpdateCheckStatus.UpToDate, null, null)));

        fixture.Panel.NeteaseMemoryClockToggle.IsChecked = false;

        Assert.False(fixture.Session.Current.System.NeteaseMemoryClock);
    });

    [StaFact]
    public void MemoryClockSwitch_ToggleOn_PersistsToConfig() => WpfTestHost.Run(() =>
    {
        using var fixture = new SystemPanelFixture(
            () => Task.FromResult(new UpdateCheckResult(UpdateCheckStatus.UpToDate, null, null)));

        fixture.Session.Update(config => config.System.NeteaseMemoryClock = false);
        fixture.Panel.NeteaseMemoryClockToggle.IsChecked = true;

        Assert.True(fixture.Session.Current.System.NeteaseMemoryClock);
    });

    [StaFact]
    public void MemoryClockSwitch_ReloadsFromExternalConfig() => WpfTestHost.Run(() =>
    {
        using var fixture = new SystemPanelFixture(
            () => Task.FromResult(new UpdateCheckResult(UpdateCheckStatus.UpToDate, null, null)));

        fixture.Session.Update(config => config.System.NeteaseMemoryClock = false);

        Assert.False(fixture.Panel.NeteaseMemoryClockToggle.IsChecked);
    });

    /// <summary>
    /// A real <see cref="ConfigService"/> in a temp directory, a
    /// <see cref="SettingsSession"/> on the test host's dispatcher, a real
    /// <see cref="HotkeyManager"/> and an initialised panel. Disposing tears all
    /// of it down.
    /// </summary>
    private sealed class SystemPanelFixture : IDisposable
    {
        private readonly TempWorkspace _workspace;

        public SystemPanelFixture(Func<Task<UpdateCheckResult>> checkUpdates)
        {
            _workspace = new TempWorkspace();
            Config = new ConfigService(
                new ConfigStore(_workspace.ConfigPath),
                Dispatcher.CurrentDispatcher);
            Session = new SettingsSession(Config);
            Hotkeys = new HotkeyManager();
            Panel = new SystemPanel();
            Panel.Initialize(Session, Hotkeys, () => true, checkUpdates);
        }

        public ConfigService Config { get; }

        public SettingsSession Session { get; }

        public HotkeyManager Hotkeys { get; }

        public SystemPanel Panel { get; }

        public void Dispose()
        {
            Panel.Dispose();
            Hotkeys.Dispose();
            Session.Dispose();
            Config.Dispose();
            _workspace.Dispose();
        }
    }

    private sealed class TempWorkspace : IDisposable
    {
        public TempWorkspace()
        {
            Root = Path.Combine(
                Path.GetTempPath(),
                "FloatingLyrics.SystemPanelTests",
                Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(Root);
            ConfigPath = Path.Combine(Root, "config.json");
        }

        public string Root { get; }

        public string ConfigPath { get; }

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
