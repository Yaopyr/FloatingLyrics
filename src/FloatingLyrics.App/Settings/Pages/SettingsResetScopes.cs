using FloatingLyrics.Core.Config;

namespace FloatingLyrics.App.Settings.Pages;

/// <summary>
/// Per-page reset scopes. Lyrics, taskbar visibility and playback source are
/// owned by 播放与歌词; appearance and layout no longer reset another page's
/// fields, and 系统 only resets startup and hotkeys.
/// </summary>
public static class SettingsResetScopes
{
    public static void ResetPlayback(AppConfig config)
    {
        ArgumentNullException.ThrowIfNull(config);

        var lyrics = new LyricConfig();
        var system = new SystemConfig();
        config.Lyrics.SyncOffsetSeconds = lyrics.SyncOffsetSeconds;
        config.Lyrics.SplitMode = lyrics.SplitMode;
        config.Lyrics.ShowTranslation = lyrics.ShowTranslation;
        config.System.FollowAnyPlayer = system.FollowAnyPlayer;
        config.System.ShowTaskbarWidget = system.ShowTaskbarWidget;
    }

    public static void ResetAppearance(AppConfig config)
    {
        ArgumentNullException.ThrowIfNull(config);

        var appearance = new AppearanceConfig();
        config.Appearance = appearance;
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
        config.Layout = layout;
    }

    public static void ResetSystem(AppConfig config)
    {
        ArgumentNullException.ThrowIfNull(config);

        var system = new SystemConfig();

        // FollowAnyPlayer and ShowTaskbarWidget are shown on 播放与歌词, so
        // neither is restored from this page.
        config.System.AutoStart = system.AutoStart;
        config.System.ToggleHotkey = system.ToggleHotkey;
        config.System.PauseHotkey = system.PauseHotkey;
        config.System.SettingsHotkey = system.SettingsHotkey;
    }
}
