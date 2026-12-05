using System.IO;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Threading;
using FloatingLyrics.App.Configuration;
using FloatingLyrics.App.Infrastructure;
using FloatingLyrics.App.Overlay;
using FloatingLyrics.App.Settings;
using FloatingLyrics.App.Settings.Theme;
using FloatingLyrics.Core.Config;

namespace FloatingLyrics.App.Tests.Settings;

/// <summary>
/// The stage settings shell: construction with the real dependencies, the
/// three-section switch, the responsive inspector width, the scope reset
/// confirmation gate (including the panel button wiring), and the dispose
/// lifecycle. The fixture ensures a process-wide <see cref="Application"/> and
/// merges the token dictionary when it is absent; it never clears the merged
/// dictionaries, so it coexists with <c>ThemeTokensTests</c>.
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

    [Theory]
    [InlineData(899, 340)]
    [InlineData(900, 340)]
    [InlineData(901, 380)]
    [InlineData(1200, 380)]
    public void InspectorWidthFor_ShrinksAtTheMinimumWindowWidth(double windowWidth, double expected) =>
        Assert.Equal(expected, StageSettingsWindow.InspectorWidthFor(windowWidth));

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

    /// <summary>
    /// Tasks 9/11/12 rely on the panel button raising the reset request and the
    /// window mapping it to the right scope, so this test drives the real button
    /// instead of the window helper.
    /// </summary>
    [StaFact]
    public void PanelResetButton_RunsConfirmationAndResetsTheMatchingScope()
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
            EnsureApplication();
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

        /// <summary>
        /// A process-wide <see cref="Application"/> is required for WPF resource
        /// lookup. It is created once and never cleared; the token dictionary is
        /// merged only when absent so another test that cleared the merged
        /// dictionaries cannot leave the window without its theme tokens.
        /// </summary>
        private static void EnsureApplication()
        {
            if (System.Windows.Application.Current is null)
            {
                _ = new System.Windows.Application();
            }

            var application = System.Windows.Application.Current!;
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
