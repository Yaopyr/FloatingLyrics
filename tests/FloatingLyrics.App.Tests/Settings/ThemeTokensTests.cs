using System.ComponentModel;
using System.Windows;
using System.Windows.Media;
using FloatingLyrics.App.Settings.Theme;
using HandyControl.Themes;

namespace FloatingLyrics.App.Tests.Settings;

/// <summary>
/// Colour token layer from design doc section 11 plus the controller that keeps
/// our token dictionaries and the HandyControl theme in sync with Windows.
/// </summary>
/// <remarks>
/// The Application-dependent test runs through <see cref="WpfTestHost"/> so the
/// single process-wide <see cref="Application"/> and the HandyControl theme
/// objects stay on one STA thread.
/// </remarks>
public class ThemeTokensTests
{
    private static readonly string[] TokenKeys =
    {
        "WindowBackground",
        "PanelBackground",
        "Stroke",
        "TextPrimary",
        "TextSecondary",
        "TextDisabled",
        "Accent",
        "OnAccent",
        "Success",
        "Warning",
        "Danger",
    };

    private static readonly string[] OverrideKeys =
    {
        "PrimaryBrush",
        "PrimaryColor",
        "RegionBrush",
        "RegionColor",
        "BackgroundBrush",
        "BackgroundColor",
        "MainContentBackgroundBrush",
        "MainContentBackgroundColor",
        "BorderBrush",
        "BorderColor",
        "SecondaryBorderBrush",
        "SecondaryBorderColor",
        "PrimaryTextBrush",
        "PrimaryTextColor",
        "SecondaryTextBrush",
        "SecondaryTextColor",
        "ThirdlyTextBrush",
        "ThirdlyTextColor",
        "SuccessBrush",
        "SuccessColor",
        "WarningBrush",
        "WarningColor",
        "DangerBrush",
        "DangerColor",
        "DefaultCornerRadius",
    };

    [Fact]
    public void DarkAndLight_ExposeTheSameKeySet()
    {
        var dark = TokenKeys.Where(ThemeTokens.Dark.Colors.ContainsKey).OrderBy(key => key, StringComparer.Ordinal);
        var light = TokenKeys.Where(ThemeTokens.Light.Colors.ContainsKey).OrderBy(key => key, StringComparer.Ordinal);

        Assert.Equal(TokenKeys.OrderBy(key => key, StringComparer.Ordinal), dark);
        Assert.Equal(TokenKeys.OrderBy(key => key, StringComparer.Ordinal), light);
        Assert.Equal(
            ThemeTokens.Dark.Colors.Keys.OrderBy(key => key, StringComparer.Ordinal),
            ThemeTokens.Light.Colors.Keys.OrderBy(key => key, StringComparer.Ordinal));
    }

    [Theory]
    [InlineData("WindowBackground")]
    [InlineData("PanelBackground")]
    [InlineData("Stroke")]
    [InlineData("TextPrimary")]
    [InlineData("TextSecondary")]
    [InlineData("TextDisabled")]
    [InlineData("Accent")]
    [InlineData("OnAccent")]
    [InlineData("Success")]
    [InlineData("Warning")]
    [InlineData("Danger")]
    public void EveryToken_IsAHexColour(string key)
    {
        AssertHexColour(ThemeTokens.Dark, key);
        AssertHexColour(ThemeTokens.Light, key);
    }

    [Theory]
    [InlineData("Dark", "WindowBackground", "#1B1B1F")]
    [InlineData("Dark", "PanelBackground", "#242429")]
    [InlineData("Dark", "Stroke", "#33333A")]
    [InlineData("Dark", "TextPrimary", "#E8E8EC")]
    [InlineData("Dark", "TextSecondary", "#9A9AA5")]
    [InlineData("Dark", "TextDisabled", "#6A6A75")]
    [InlineData("Dark", "Accent", "#6E9BFF")]
    [InlineData("Dark", "OnAccent", "#FFFFFF")]
    [InlineData("Dark", "Success", "#3FBF7F")]
    [InlineData("Dark", "Warning", "#E0A030")]
    [InlineData("Dark", "Danger", "#E5484D")]
    [InlineData("Light", "WindowBackground", "#F6F7F9")]
    [InlineData("Light", "PanelBackground", "#FFFFFF")]
    [InlineData("Light", "Stroke", "#E3E5EA")]
    [InlineData("Light", "TextPrimary", "#1A1C20")]
    [InlineData("Light", "TextSecondary", "#5F6672")]
    [InlineData("Light", "TextDisabled", "#A0A6B0")]
    [InlineData("Light", "Accent", "#3B6FE0")]
    [InlineData("Light", "OnAccent", "#FFFFFF")]
    [InlineData("Light", "Success", "#1F9D55")]
    [InlineData("Light", "Warning", "#B7791F")]
    [InlineData("Light", "Danger", "#D93A3A")]
    public void TokenValues_MatchDesignDocSection11(string theme, string key, string expected)
    {
        var tokens = theme == "Dark" ? ThemeTokens.Dark : ThemeTokens.Light;

        Assert.Equal(expected, tokens.Colors[key]);
    }

    [Fact]
    public void ResourceKey_UsesTheThemeTokensPrefix()
    {
        Assert.Equal("ThemeTokens.Accent", ThemeTokens.ResourceKey("Accent"));
    }

    // One Application instance per AppDomain, so every assertion that needs real
    // application resources runs on the shared WPF host thread.
    [StaFact]
    public void DictionariesAndController_KeepBothLayersInSync() => WpfTestHost.Run(() =>
    {
        var application = Application.Current ?? new Application();
        var merged = application.Resources.MergedDictionaries;
        merged.Clear();

        var themeResources = new ThemeResources { RequestedTheme = ApplicationTheme.Dark };
        ((ISupportInitialize)themeResources).BeginInit();
        merged.Add(themeResources);
        ((ISupportInitialize)themeResources).EndInit();

        var theme = new Theme();
        ((ISupportInitialize)theme).BeginInit();
        merged.Add(theme);
        ((ISupportInitialize)theme).EndInit();

        merged.Add(SystemThemeController.CreateTokenDictionary(isDark: true));

        AssertDictionariesMatchTokens();

        var window = new Window();
        var controller = new SystemThemeController();
        controller.Attach(window);
        var initial = controller.IsDark;

        var observed = new List<bool>();
        controller.IsDarkChanged += observed.Add;

        controller.ApplySystemTheme(!initial);

        Assert.Equal(new[] { !initial }, observed);
        Assert.Equal(!initial, controller.IsDark);
        AssertTokensApplied(application, !initial);
        Assert.False(ThemeManager.Current.UsingSystemTheme);
        Assert.Equal(
            !initial ? ApplicationTheme.Dark : ApplicationTheme.Light,
            ThemeManager.Current.ActualApplicationTheme);

        controller.ApplySystemTheme(!initial);
        Assert.Single(observed);

        controller.ApplySystemTheme(initial);
        Assert.Equal(new[] { !initial, initial }, observed);
        Assert.Equal(initial, controller.IsDark);
        AssertTokensApplied(application, initial);
        Assert.False(ThemeManager.Current.UsingSystemTheme);
        Assert.Equal(
            initial ? ApplicationTheme.Dark : ApplicationTheme.Light,
            ThemeManager.Current.ActualApplicationTheme);

        controller.Detach();
        controller.Detach();
    });

    private static void AssertDictionariesMatchTokens()
    {
        var dark = SystemThemeController.CreateTokenDictionary(isDark: true);
        var light = SystemThemeController.CreateTokenDictionary(isDark: false);

        foreach (var (dictionary, tokens) in new[] { (dark, ThemeTokens.Dark), (light, ThemeTokens.Light) })
        {
            foreach (var key in TokenKeys)
            {
                var brush = Assert.IsType<SolidColorBrush>(dictionary[ThemeTokens.ResourceKey(key)]);
                Assert.Equal(ToColor(tokens.Colors[key]), brush.Color);
            }

            foreach (var key in OverrideKeys)
            {
                Assert.True(dictionary.Contains(key), $"override key '{key}' is missing from the token dictionary.");
            }

            var accent = Assert.IsType<SolidColorBrush>(dictionary["PrimaryBrush"]);
            Assert.Equal(ToColor(tokens.Colors["Accent"]), accent.Color);
            Assert.Equal(ToColor(tokens.Colors["Accent"]), Assert.IsType<Color>(dictionary["PrimaryColor"]));
            Assert.Equal(new CornerRadius(4), Assert.IsType<CornerRadius>(dictionary["DefaultCornerRadius"]));
        }

        Assert.Equal(KeysOf(dark), KeysOf(light));
    }

    private static void AssertTokensApplied(Application application, bool isDark)
    {
        var tokens = isDark ? ThemeTokens.Dark : ThemeTokens.Light;

        foreach (var key in TokenKeys)
        {
            var brush = Assert.IsType<SolidColorBrush>(application.Resources[ThemeTokens.ResourceKey(key)]);
            Assert.Equal(ToColor(tokens.Colors[key]), brush.Color);
        }

        // Our dictionary has to stay the last merged dictionary so that its keys
        // keep overriding the HandyControl theme dictionaries.
        var last = application.Resources.MergedDictionaries[^1];
        Assert.Contains(
            isDark ? "ThemeDictionary.Dark.xaml" : "ThemeDictionary.Light.xaml",
            last.Source?.ToString() ?? string.Empty,
            StringComparison.OrdinalIgnoreCase);
    }

    private static string[] KeysOf(ResourceDictionary dictionary) => dictionary.Keys
        .Cast<object>()
        .Select(key => key?.ToString() ?? string.Empty)
        .OrderBy(key => key, StringComparer.Ordinal)
        .ToArray();

    private static void AssertHexColour(ThemeTokens tokens, string key)
    {
        Assert.True(tokens.Colors.ContainsKey(key), $"token '{key}' is missing.");
        Assert.Matches("^#([0-9A-Fa-f]{6}|[0-9A-Fa-f]{8})$", tokens.Colors[key]);
    }

    private static Color ToColor(string hex) => (Color)ColorConverter.ConvertFromString(hex);
}
