using System.IO;
using System.Windows.Threading;
using FloatingLyrics.App.Configuration;
using FloatingLyrics.App.Infrastructure;
using FloatingLyrics.App.Overlay;
using FloatingLyrics.App.Settings;
using FloatingLyrics.Core.Config;

namespace FloatingLyrics.App.Tests.Settings;

/// <summary>
/// The stage settings shell: construction with the real dependencies, the
/// three-section switch, the scope reset confirmation gate, and the dispose
/// lifecycle. The window is never shown here, so the tests do not depend on a
/// process-wide <see cref="System.Windows.Application"/> or on App.xaml's merged
/// dictionaries; missing dynamic-resource tokens simply stay unresolved.
/// </summary>
public class StageSettingsWindowTests
{
    [StaFact]
    public void Constructor_WithRealDependencies_DoesNotThrow()
    {
        using var fixture = new WindowFixture();
        using var window = fixture.CreateWindow();

        Assert.Equal("浮动歌词设置", window.Title);
        Assert.NotNull(window.Session);
        Assert.Same(fixture.Config.Current, window.Session.Current);
    }

    [StaFact]
    public void SwitchingSections_ShowsPanelsInOrder()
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
    }

    [StaFact]
    public void ConfirmingScopeReset_RestoresOnlyThatScope()
    {
        using var fixture = new WindowFixture();
        using var window = fixture.CreateWindow();
        var config = fixture.Config;

        config.Update(current =>
        {
            current.Appearance.FontSize = 40;
            current.Animation.ColorGlow = false;
            current.Animation.SpeedMultiplier = 1.5;
            current.Layout.MaxVisibleLines = 4;
            current.Lyrics.SyncOffsetSeconds = 2.5;
            current.Lyrics.ShowTranslation = true;
            current.Lyrics.SplitMode = LyricSplitMode.Word;
            current.System.AutoStart = true;
        });

        var defaults = AppConfig.CreateDefault();
        window.ConfirmReset = _ => true;
        window.RequestResetScope(SettingsScope.Appearance);

        Assert.Equal(defaults.Appearance.FontSize, config.Current.Appearance.FontSize);
        Assert.Equal(defaults.Animation.ColorGlow, config.Current.Animation.ColorGlow);
        Assert.Equal(defaults.Lyrics.ShowTranslation, config.Current.Lyrics.ShowTranslation);
        Assert.Equal(defaults.Lyrics.SplitMode, config.Current.Lyrics.SplitMode);

        // The other scopes must survive untouched.
        Assert.Equal(1.5, config.Current.Animation.SpeedMultiplier);
        Assert.Equal(4, config.Current.Layout.MaxVisibleLines);
        Assert.Equal(2.5, config.Current.Lyrics.SyncOffsetSeconds);
        Assert.True(config.Current.System.AutoStart);
    }

    [StaFact]
    public void CancellingScopeReset_LeavesConfigurationUntouched()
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
    }

    [StaFact]
    public void Dispose_ThenShowOrActivate_DoesNotThrow()
    {
        using var fixture = new WindowFixture();
        var window = fixture.CreateWindow();

        window.Dispose();
        window.Dispose();
        window.ShowOrActivate();
    }

    private sealed class WindowFixture : IDisposable
    {
        private readonly TempWorkspace _workspace = new();

        public WindowFixture()
        {
            Config = new ConfigService(new ConfigStore(_workspace.ConfigPath), Dispatcher.CurrentDispatcher);
            Monitors = new MonitorService();
            Overlay = new OverlayManager(Monitors, new GlyphBitmapCache(), Config);
            Hotkeys = new HotkeyManager();
        }

        public ConfigService Config { get; }

        public MonitorService Monitors { get; }

        public OverlayManager Overlay { get; }

        public HotkeyManager Hotkeys { get; }

        public StageSettingsWindow CreateWindow() =>
            new(Config, Overlay, Monitors, engine: null, Hotkeys);

        public void Dispose()
        {
            Hotkeys.Dispose();
            Overlay.Dispose();
            Monitors.Dispose();
            Config.Dispose();
            _workspace.Dispose();
        }
    }

    private sealed class TempWorkspace : IDisposable
    {
        public TempWorkspace()
        {
            Root = Path.Combine(Path.GetTempPath(), "FloatingLyrics.StageSettingsWindowTests", Guid.NewGuid().ToString("N"));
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
