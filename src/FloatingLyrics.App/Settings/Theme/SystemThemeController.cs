using System.IO;
using System.Security;
using System.Windows;
using FloatingLyrics.App.Infrastructure;
using HandyControl.Themes;
using Microsoft.Win32;

namespace FloatingLyrics.App.Settings.Theme;

/// <summary>
/// Follows the Windows app theme (light/dark) and keeps two layers in sync: the
/// HandyControl theme and our own token dictionaries. HandyControl's own
/// system-follow switch stays off so that a single decision drives both layers.
/// </summary>
internal sealed class SystemThemeController
{
    private const string PersonalizeKeyPath = @"Software\Microsoft\Windows\CurrentVersion\Themes\Personalize";
    private const string AppsUseLightThemeValueName = "AppsUseLightTheme";
    private const string DarkDictionaryFileName = "ThemeDictionary.Dark.xaml";
    private const string LightDictionaryFileName = "ThemeDictionary.Light.xaml";

    private Window? _window;

    /// <summary>Raised on the UI thread after the theme has been applied and changed.</summary>
    public event Action<bool>? IsDarkChanged;

    /// <summary>The theme currently applied to the application resources.</summary>
    public bool IsDark { get; private set; }

    /// <summary>
    /// Applies the current Windows theme and starts listening for theme changes.
    /// The window supplies the dispatcher that system notifications are marshalled to.
    /// </summary>
    public void Attach(Window window)
    {
        ArgumentNullException.ThrowIfNull(window);

        Detach();
        _window = window;
        SystemEvents.UserPreferenceChanged += OnUserPreferenceChanged;
        ApplySystemTheme(ReadSystemIsDark());
    }

    /// <summary>Stops listening for theme changes; the applied theme is left as is.</summary>
    public void Detach()
    {
        SystemEvents.UserPreferenceChanged -= OnUserPreferenceChanged;
        _window = null;
    }

    /// <summary>
    /// Switches both layers to <paramref name="isDark"/>. Safe to call repeatedly:
    /// <see cref="IsDarkChanged"/> only fires when the applied theme actually changes.
    /// </summary>
    internal void ApplySystemTheme(bool isDark)
    {
        var application = System.Windows.Application.Current
            ?? throw new InvalidOperationException("SystemThemeController requires a running WPF application.");

        var dictionaries = application.Resources.MergedDictionaries;
        var expectedTheme = isDark ? ApplicationTheme.Dark : ApplicationTheme.Light;
        var existing = dictionaries.FirstOrDefault(IsTokenDictionary);
        if (existing is not null
            && IsDark == isDark
            && IsDictionaryFor(existing, isDark)
            && ReferenceEquals(dictionaries[^1], existing)
            && !ThemeManager.Current.UsingSystemTheme
            && ThemeManager.Current.ActualApplicationTheme == expectedTheme)
        {
            // Already in the requested state; re-applying would only re-parse
            // the theme dictionaries (system preference events fire often).
            return;
        }

        // HandyControl follows our decision instead of reading the system itself,
        // so the two layers cannot disagree.
        var themeManager = ThemeManager.Current;
        themeManager.UsingSystemTheme = false;
        themeManager.ApplicationTheme = expectedTheme;

        var replacement = CreateTokenDictionary(isDark);
        if (existing is null)
        {
            dictionaries.Add(replacement);
        }
        else
        {
            dictionaries[dictionaries.IndexOf(existing)] = replacement;
        }

        // Our dictionary must stay last so its keys keep overriding the
        // HandyControl theme dictionaries merged before it.
        if (!ReferenceEquals(dictionaries[^1], replacement))
        {
            dictionaries.Remove(replacement);
            dictionaries.Add(replacement);
        }

        var changed = IsDark != isDark;
        IsDark = isDark;
        if (changed)
        {
            IsDarkChanged?.Invoke(isDark);
        }
    }

    /// <summary>Loads one of the two token dictionaries from this assembly.</summary>
    internal static ResourceDictionary CreateTokenDictionary(bool isDark) => new()
    {
        Source = new Uri(
            $"pack://application:,,,/{typeof(SystemThemeController).Assembly.GetName().Name};component/Settings/Theme/{(isDark ? DarkDictionaryFileName : LightDictionaryFileName)}",
            UriKind.Absolute),
    };

    /// <summary>Reads the Windows app theme; a missing or unreadable value means light.</summary>
    internal static bool ReadSystemIsDark()
    {
        try
        {
            using var key = Registry.CurrentUser.OpenSubKey(PersonalizeKeyPath);
            return key?.GetValue(AppsUseLightThemeValueName) is int appsUseLightTheme && appsUseLightTheme == 0;
        }
        catch (Exception ex) when (ex is SecurityException or UnauthorizedAccessException or IOException)
        {
            AppLog.Warn($"Windows theme could not be read: {ex.Message}");
            return false;
        }
    }

    private static bool IsTokenDictionary(ResourceDictionary dictionary) =>
        IsDictionaryFor(dictionary, isDark: true) || IsDictionaryFor(dictionary, isDark: false);

    private static bool IsDictionaryFor(ResourceDictionary dictionary, bool isDark)
    {
        var source = dictionary.Source?.OriginalString;
        var fileName = isDark ? DarkDictionaryFileName : LightDictionaryFileName;
        return source is not null && source.EndsWith(fileName, StringComparison.OrdinalIgnoreCase);
    }

    private void OnUserPreferenceChanged(object sender, UserPreferenceChangedEventArgs e)
    {
        if (e.Category != UserPreferenceCategory.General)
        {
            return;
        }

        var window = _window;
        if (window is null)
        {
            return;
        }

        if (window.Dispatcher.CheckAccess())
        {
            RefreshFromSystem();
            return;
        }

        window.Dispatcher.BeginInvoke(new Action(RefreshFromSystem));
    }

    private void RefreshFromSystem()
    {
        if (_window is null)
        {
            return;
        }

        ApplySystemTheme(ReadSystemIsDark());
    }
}
