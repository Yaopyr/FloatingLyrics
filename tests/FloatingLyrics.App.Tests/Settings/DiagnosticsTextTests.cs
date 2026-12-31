using FloatingLyrics.App.Infrastructure.NeteaseMemory;
using FloatingLyrics.App.Playback;
using FloatingLyrics.App.Settings.Controls;
using FloatingLyrics.Core.Playback;

namespace FloatingLyrics.App.Tests.Settings;

/// <summary>
/// Pure text helpers behind the top-bar song capsule and the diagnostics
/// flyout (design doc section 10): song title/artist fallbacks, the one-line
/// capsule summary and the rule that decides when the SMTC guidance banner is
/// shown.
/// </summary>
public class DiagnosticsTextTests
{
    private static PlaybackSample Sample(string title = "晴天", string artist = "周杰伦") =>
        new(
            title,
            artist,
            TimeSpan.FromMinutes(4),
            TimeSpan.Zero,
            IsPlaying: true,
            DateTimeOffset.Now,
            SourceId: "netease",
            Capabilities: default);

    [Fact]
    public void SongTitle_WithoutSample_ShowsThePlaceholder() =>
        Assert.Equal("未检测到正在播放的歌曲", DiagnosticsText.SongTitle(null));

    [Fact]
    public void SongTitle_WithSample_UsesTheSampleTitle() =>
        Assert.Equal("晴天", DiagnosticsText.SongTitle(Sample()));

    [Fact]
    public void SongArtist_WithSample_UsesTheSampleArtist() =>
        Assert.Equal("周杰伦", DiagnosticsText.SongArtist(Sample()));

    [Fact]
    public void SongArtist_WithoutSample_IsEmpty() =>
        Assert.Equal(string.Empty, DiagnosticsText.SongArtist(null));

    [Fact]
    public void CapsuleSummary_WithoutSample_IncludesTheStatus()
    {
        var summary = DiagnosticsText.CapsuleSummary(null, "等待网易云音乐播放");

        Assert.Contains("未检测到正在播放的歌曲", summary);
        Assert.Contains("等待网易云音乐播放", summary);
    }

    [Fact]
    public void CapsuleSummary_WithSample_IncludesTitleArtistAndStatus()
    {
        var summary = DiagnosticsText.CapsuleSummary(Sample(), "歌词已加载");

        Assert.Contains("晴天", summary);
        Assert.Contains("周杰伦", summary);
        Assert.Contains("歌词已加载", summary);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(3)]
    [InlineData(7)]
    public void ShouldShowSmtcGuide_IsFalseWhileTheWaitIsShort(int seconds) =>
        Assert.False(DiagnosticsText.ShouldShowSmtcGuide(
            null,
            "等待网易云音乐播放",
            TimeSpan.FromSeconds(seconds)));

    [Fact]
    public void ShouldShowSmtcGuide_IsTrueWithoutASampleAfterTheThreshold() =>
        Assert.True(DiagnosticsText.ShouldShowSmtcGuide(
            null,
            "等待网易云音乐播放",
            TimeSpan.FromSeconds(30)));

    [Fact]
    public void ShouldShowSmtcGuide_IsFalseWhenASampleExists() =>
        Assert.False(DiagnosticsText.ShouldShowSmtcGuide(
            Sample(),
            "歌词已加载",
            TimeSpan.FromSeconds(30)));

    [Fact]
    public void IsMatching_IsTrueForTheMatchingStatus() =>
        Assert.True(DiagnosticsText.IsMatching("匹配歌曲…"));

    [Theory]
    [InlineData("等待网易云音乐播放")]
    [InlineData("歌词已加载")]
    [InlineData("未匹配到歌词")]
    [InlineData("")]
    public void IsMatching_IsFalseForOtherStatuses(string status) =>
        Assert.False(DiagnosticsText.IsMatching(status));

    [Theory]
    [InlineData(ClockSource.NetEaseMemory, "内存时钟")]
    [InlineData(ClockSource.SmtcTimeline, "SMTC 时间轴")]
    [InlineData(ClockSource.NoProgress, "无进度")]
    [InlineData(ClockSource.FreeRun, "无进度")]
    public void ClockSourceLabel_MapsToTheDiagnosticsCopy(ClockSource source, string expected) =>
        Assert.Equal(expected, DiagnosticsText.ClockSourceLabel(source));

    [Fact]
    public void TimelineLine_WithoutReading_ShowsZeroesAndPlaceholder()
    {
        var line = DiagnosticsText.TimelineLine(TimeSpan.Zero, TimeSpan.Zero, null);

        Assert.Equal("Position 0:00.000 · Duration 0:00.000 · LastUpdatedTime —", line);
    }

    [Fact]
    public void TimelineLine_WithReading_FormatsPositionDurationAndTimestamp()
    {
        var updated = new DateTimeOffset(2026, 12, 31, 9, 5, 7, TimeSpan.FromHours(8));

        var line = DiagnosticsText.TimelineLine(
            TimeSpan.FromSeconds(73.25),
            TimeSpan.FromMinutes(4),
            updated);

        Assert.Equal("Position 1:13.250 · Duration 4:00.000 · LastUpdatedTime 09:05:07", line);
    }

    [Fact]
    public void MemoryReadLabel_WhenSwitchOff_ShowsDisabled() =>
        Assert.Equal("未启用", DiagnosticsText.MemoryReadLabel(MemoryClockDiagnostics.Disabled));

    [Fact]
    public void MemoryReadLabel_OnHit_ShowsHit() =>
        Assert.Equal(
            "已命中",
            DiagnosticsText.MemoryReadLabel(new MemoryClockDiagnostics(true, NeteaseMemoryStatus.Hit, null)));

    [Fact]
    public void MemoryReadLabel_WhenProcessMissing_ShowsProcessNotFound() =>
        Assert.Equal(
            "未找到网易云进程",
            DiagnosticsText.MemoryReadLabel(new MemoryClockDiagnostics(true, NeteaseMemoryStatus.ProcessNotFound, null)));

    [Fact]
    public void MemoryReadLabel_OnThirtyTwoBit_ShowsTheBitnessNote() =>
        Assert.Equal(
            "32 位客户端（未读取）",
            DiagnosticsText.MemoryReadLabel(new MemoryClockDiagnostics(true, NeteaseMemoryStatus.ThirtyTwoBit, null)));

    [Theory]
    [InlineData(NeteaseMemoryStatus.ScanFailed, 15, "退避中（下次重试 15s）")]
    [InlineData(NeteaseMemoryStatus.AttachFailed, 5, "退避中（下次重试 5s）")]
    public void MemoryReadLabel_WhileRetrying_ShowsBackoffDelay(
        NeteaseMemoryStatus status,
        int seconds,
        string expected) =>
        Assert.Equal(
            expected,
            DiagnosticsText.MemoryReadLabel(
                new MemoryClockDiagnostics(true, status, TimeSpan.FromSeconds(seconds))));

    [Fact]
    public void MemoryReadLabel_WithoutStatus_FallsBackToProcessNotFound() =>
        Assert.Equal(
            "未找到网易云进程",
            DiagnosticsText.MemoryReadLabel(new MemoryClockDiagnostics(true, null, null)));

    [Fact]
    public void CanSeek_IsAlwaysFalseForTheDiagnosticsRow() =>
        Assert.Equal("false", DiagnosticsText.CanSeekValue);
}
