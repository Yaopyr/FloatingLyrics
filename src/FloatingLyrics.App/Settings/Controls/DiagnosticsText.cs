using FloatingLyrics.App.Playback;

namespace FloatingLyrics.App.Settings.Controls;

/// <summary>
/// Pure text rules for the top-bar song capsule and the diagnostics flyout
/// (design doc section 10). Keeping them here means the capsule summary and the
/// SMTC guidance decision can be tested without a running engine or window.
/// </summary>
internal static class DiagnosticsText
{
    /// <summary>How long the app waits without a NetEase session before showing the SMTC guide.</summary>
    public static readonly TimeSpan SmtcGuideDelay = TimeSpan.FromSeconds(8);

    /// <summary>
    /// The engine's in-progress match status (design doc section 7 item 57).
    /// Kept here so the loading indicator can be derived from the status string
    /// without scattering the literal across XAML and code-behind.
    /// </summary>
    public const string MatchingStatus = "匹配歌曲…";

    /// <summary>
    /// SMTC guidance copy from design doc section 7 item 59. Shown verbatim in
    /// the flyout banner and the below-capsule banner.
    /// </summary>
    public const string SmtcGuideMessage =
        "FloatingLyrics 通过 Windows 系统媒体控制（SMTC）读取网易云播放状态。"
        + "若网易云正在播放但这里一直等待：请使用网易云桌面版，打开网易云「设置 → 系统 → 开启 SMTC」，"
        + "然后完全退出并重启网易云；Windows 11 按 Win+A、Windows 10 查看音量浮层，确认能看到网易云播放卡片。"
        + "系统需 Windows 10 19041 或更高。";

    /// <summary>Song title, or the no-playback placeholder when there is no sample.</summary>
    public static string SongTitle(PlaybackSample? sample) =>
        sample is null
            ? "未检测到正在播放的歌曲"
            : string.IsNullOrWhiteSpace(sample.Title)
                ? "未知歌曲"
                : sample.Title.Trim();

    /// <summary>Song artist, or an empty string when there is no sample.</summary>
    public static string SongArtist(PlaybackSample? sample) =>
        sample is null
            ? string.Empty
            : string.IsNullOrWhiteSpace(sample.Artist)
                ? "未知歌手"
                : sample.Artist.Trim();

    /// <summary>
    /// One-line capsule text: the song and artist when a sample exists, the
    /// placeholder otherwise, followed by the match status when it is known.
    /// </summary>
    public static string CapsuleSummary(PlaybackSample? sample, string status)
    {
        var statusPart = string.IsNullOrWhiteSpace(status) ? string.Empty : status.Trim();

        if (sample is null)
        {
            return statusPart.Length == 0
                ? "♪ 未检测到正在播放的歌曲"
                : $"♪ 未检测到正在播放的歌曲 · {statusPart}";
        }

        var song = $"{SongTitle(sample)} · {SongArtist(sample)}";

        return statusPart.Length == 0 ? $"♪ {song}" : $"♪ {song} · {statusPart}";
    }

    /// <summary>True while the engine is resolving the current song.</summary>
    public static bool IsMatching(string status) =>
        string.Equals(status, MatchingStatus, StringComparison.Ordinal);

    /// <summary>
    /// True once there has been no NetEase session for longer than
    /// <see cref="SmtcGuideDelay"/>; a live sample always suppresses the guide.
    /// </summary>
    public static bool ShouldShowSmtcGuide(PlaybackSample? sample, string status, TimeSpan waiting) =>
        sample is null && waiting >= SmtcGuideDelay;
}
