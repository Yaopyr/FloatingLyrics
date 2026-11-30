using FloatingLyrics.Core.Config;

namespace FloatingLyrics.App.Settings.Pages;

/// <summary>
/// Per-page reset scopes. Each method mutates only the configuration fields
/// that are visible on that page; sections shared with another page (Lyrics
/// between 播放 and 外观, System between 布局 and 系统) are reset field by field
/// so the other page's values survive.
/// </summary>
public static class SettingsResetScopes
{
    public static void ResetPlayback(AppConfig config)
    {
        ArgumentNullException.ThrowIfNull(config);

        var lyrics = new LyricConfig();
        var system = new SystemConfig();
        config.Lyrics.SyncOffsetSeconds = lyrics.SyncOffsetSeconds;
        config.System.FollowAnyPlayer = system.FollowAnyPlayer;
    }

    public static void ResetAppearance(AppConfig config)
    {
        ArgumentNullException.ThrowIfNull(config);

        var appearance = new AppearanceConfig();
        var lyrics = new LyricConfig();
        config.Appearance = appearance;
        config.Lyrics.SplitMode = lyrics.SplitMode;
        config.Lyrics.ShowTranslation = lyrics.ShowTranslation;
    }

    public static void ResetAnimation(AppConfig config)
    {
        ArgumentNullException.ThrowIfNull(config);

        config.Animation = new AnimationConfig();
    }

    public static void ResetLayout(AppConfig config)
    {
        ArgumentNullException.ThrowIfNull(config);

        var layout = new LayoutConfig();
        var system = new SystemConfig();
        config.Layout = layout;
        config.System.ShowTaskbarWidget = system.ShowTaskbarWidget;
    }

    public static void ResetSystem(AppConfig config)
    {
        ArgumentNullException.ThrowIfNull(config);

        var system = new SystemConfig();

        // FollowAnyPlayer is shown on 播放 and ShowTaskbarWidget on 布局, so
        // neither is restored from this page.
        config.System.HideOnFullscreen = system.HideOnFullscreen;
        config.System.AutoStart = system.AutoStart;
        config.System.ToggleHotkey = system.ToggleHotkey;
        config.System.PauseHotkey = system.PauseHotkey;
        config.System.SettingsHotkey = system.SettingsHotkey;
    }
}
