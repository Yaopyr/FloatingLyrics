using System.Globalization;
using FloatingLyrics.App.Infrastructure.NeteaseMemory;
using FloatingLyrics.App.Playback;
using FloatingLyrics.Core.Playback;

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

    /// <summary>Chinese label for the clock source the current sample is driven by.</summary>
    public static string ClockSourceLabel(ClockSource source) => source switch
    {
        ClockSource.NetEaseMemory => "内存时钟",
        ClockSource.SmtcTimeline => "SMTC 时间轴",
        _ => "无进度",
    };

    /// <summary>
    /// Raw SMTC timeline row: position, duration and the last-updated instant,
    /// with an em dash placeholder when no timestamp has been read.
    /// </summary>
    public static string TimelineLine(TimeSpan position, TimeSpan duration, DateTimeOffset? lastUpdated)
    {
        var updated = lastUpdated is { } value && value != default
            ? value.ToString("HH:mm:ss", CultureInfo.InvariantCulture)
            : "—";

        return $"Position {FormatClockTime(position)} · Duration {FormatClockTime(duration)} · LastUpdatedTime {updated}";
    }

    /// <summary>Chinese label for the memory-clock sampler's current read state.</summary>
    public static string MemoryReadLabel(MemoryClockDiagnostics diagnostics)
    {
        if (!diagnostics.Enabled)
        {
            return "未启用";
        }

        switch (diagnostics.LastStatus)
        {
            case NeteaseMemoryStatus.Hit:
                return "已命中";
            case NeteaseMemoryStatus.ProcessNotFound:
                return "未找到网易云进程";
            case NeteaseMemoryStatus.ThirtyTwoBit:
                return "32 位客户端（未读取）";
            case NeteaseMemoryStatus.AttachFailed:
            case NeteaseMemoryStatus.ScanFailed:
                var seconds = diagnostics.BackoffDelay is { } delay
                    ? (int)Math.Ceiling(delay.TotalSeconds)
                    : 0;
                return $"退避中（下次重试 {seconds}s）";
            default:
                return "未找到网易云进程";
        }
    }

    /// <summary>Non-seekable invariant: the NetEase session never exposes a progress drag.</summary>
    public const string CanSeekValue = "false";

    private static string FormatClockTime(TimeSpan value) =>
        value.TotalHours >= 1
            ? value.ToString(@"h\:mm\:ss", CultureInfo.InvariantCulture)
            : value.ToString(@"m\:ss\.fff", CultureInfo.InvariantCulture);
}
