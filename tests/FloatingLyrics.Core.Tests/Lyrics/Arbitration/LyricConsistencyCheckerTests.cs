using FloatingLyrics.Core.Lyrics;

namespace FloatingLyrics.Core.Lyrics.Arbitration;

public class LyricConsistencyCheckerTests
{
    [Fact]
    public void IdenticalDocuments_Pass()
    {
        var baseline = Doc((0, "背靠在树枝上"), (4, "雨滴穿过屋檐"), (9, "风吹过街巷"), (14, "夜色渐深沉"));
        var candidate = Doc((0, "背靠在树枝上"), (4, "雨滴穿过屋檐"), (9, "风吹过街巷"), (14, "夜色渐深沉"));

        var result = LyricConsistencyChecker.Check(baseline, candidate);

        Assert.True(result.Passed, result.Reason);
    }

    [Fact]
    public void ConstantTimeOffset_StillPasses()
    {
        var baseline = Doc((0, "背靠在树枝上"), (4, "雨滴穿过屋檐"), (9, "风吹过街巷"), (14, "夜色渐深沉"));
        // The candidate is a few seconds early across every line; the whole-song
        // median offset is stripped before the alignment check.
        var candidate = Doc((2, "背靠在树枝上"), (6, "雨滴穿过屋檐"), (11, "风吹过街巷"), (16, "夜色渐深沉"));

        var result = LyricConsistencyChecker.Check(baseline, candidate);

        Assert.True(result.Passed, result.Reason);
    }

    [Fact]
    public void PunctuationAndCase_DoNotBreakSimilarity()
    {
        var baseline = Doc((0, "雨后的清晨"), (4, "路过了老巷"), (9, "阳光在墙上"), (14, "慢慢地移动"));
        var candidate = Doc((0, "雨后的清晨！"), (4, "路过了老巷。"), (9, "阳光在墙上"), (14, "慢慢地，移动"));

        var result = LyricConsistencyChecker.Check(baseline, candidate);

        Assert.True(result.Passed, result.Reason);
    }

    [Fact]
    public void LineCountFarApart_Rejected()
    {
        var baseline = Doc(Enumerable.Range(0, 12).Select(i => (Seconds: (double)(i * 4), Text: $"基线第{i}句歌词文本")).ToArray());
        var candidate = Doc((0, "完全不同的一首歌曲"), (4, "另一段毫无关系"), (9, "不相干的内容"), (14, "互不相关的歌词"));

        var result = LyricConsistencyChecker.Check(baseline, candidate);

        Assert.False(result.Passed);
        Assert.Contains("line count", result.Reason, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void UnrelatedText_Rejected()
    {
        var baseline = Doc((0, "背靠在树枝上"), (4, "雨滴穿过屋檐"), (9, "风吹过街巷"), (14, "夜色渐深沉"), (19, "路灯已点亮"), (24, "行人渐稀少"));
        var candidate = Doc((0, "星际穿越到银河"), (4, "量子跃迁穿越黑洞"), (9, "外星文明在低语"), (14, "曲率引擎在轰鸣"), (19, "跃迁进入了虫洞"), (24, "尘埃落向了远方"));

        var result = LyricConsistencyChecker.Check(baseline, candidate);

        Assert.False(result.Passed);
        Assert.Contains("similarity", result.Reason, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void HalfTheLinesMisaligned_Rejected()
    {
        var baseline = Doc(Enumerable.Range(0, 6).Select(i => (Seconds: (double)(i * 4), Text: $"对齐的第{i}句歌词")).ToArray());
        // Alternating lines sit at the ±2 s window edge on opposite sides; they
        // pair, but after the median offset half the lines stay beyond 1.5 s.
        var candidate = Doc(
            (2, "对齐的第0句歌词"), (2, "对齐的第1句歌词"),
            (10, "对齐的第2句歌词"), (10, "对齐的第3句歌词"),
            (18, "对齐的第4句歌词"), (18, "对齐的第5句歌词"));

        var result = LyricConsistencyChecker.Check(baseline, candidate);

        Assert.False(result.Passed);
        Assert.Contains("align", result.Reason, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void ShortSong_MatchingLines_Pass()
    {
        var baseline = Doc((0, "短歌第一句"), (4, "短歌第二句"), (9, "短歌第三句"));
        var candidate = Doc((0, "短歌第一句"), (4, "短歌第二句"), (9, "短歌第三句"));

        var result = LyricConsistencyChecker.Check(baseline, candidate);

        Assert.True(result.Passed, result.Reason);
    }

    [Fact]
    public void ShortSong_LineCountDiffers_Rejected()
    {
        var baseline = Doc((0, "短歌第一句"), (4, "短歌第二句"), (9, "短歌第三句"));
        var candidate = Doc((0, "短歌第一句"), (4, "短歌第二句"), (9, "短歌第三句"), (14, "多出来的一句"));

        var result = LyricConsistencyChecker.Check(baseline, candidate);

        Assert.False(result.Passed);
        Assert.Contains("short song", result.Reason, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void ShortSong_DifferentText_Rejected()
    {
        var baseline = Doc((0, "短歌第一句"), (4, "短歌第二句"), (9, "短歌第三句"));
        var candidate = Doc((0, "另外一首完全"), (4, "不相干的歌曲"), (9, "写着别的歌词"));

        var result = LyricConsistencyChecker.Check(baseline, candidate);

        Assert.False(result.Passed);
    }

    private static LyricDocument Doc(params (double Seconds, string Text)[] lines)
    {
        var result = new List<LyricLine>();
        foreach (var (seconds, text) in lines)
        {
            var start = TimeSpan.FromSeconds(seconds);
            result.Add(new LyricLine(start, start + TimeSpan.FromSeconds(3), text, null, []));
        }

        return new LyricDocument(result);
    }
}
