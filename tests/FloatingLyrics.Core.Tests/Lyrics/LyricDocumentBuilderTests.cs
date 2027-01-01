namespace FloatingLyrics.Core.Lyrics;

public class LyricDocumentBuilderTests
{
    private const string MixedYrc = """
{"t":0,"c":[{"tx":"作词: 李荣浩"}]}
{"t":1000,"c":[{"tx":"作曲: 李荣浩"}]}
{"t":2000,"c":[{"tx":"编曲: 李荣浩"}]}
{"t":3000,"c":[{"tx":"制作人: 李荣浩"}]}
[25580,3200](25580,360,0)背(25940,360,0)靠(26300,290,0)在(26590,670,0)树(27260,380,0)枝(27640,1140,0)上
[29760,5110](29760,430,0)蜻(30190,360,0)蜓(30550,360,0)落(30910,1000,0)在(31910,340,0)露(32250,380,0)水(32630,340,0)旁(32970,360,0)乘(33330,1540,0)凉
""";

    [Fact]
    public void Build_MergesTranslation_AndComputesEnds()
    {
        var doc = new LyricDocumentBuilder().Build(
            "[00:01.00]你好世界\n[00:03.00]第二句",
            "[00:01.00]Hello world",
            null);

        Assert.Equal(2, doc.Lines.Count);
        Assert.Equal("Hello world", doc.Lines[0].Translation);
        Assert.Equal(2000, (doc.Lines[0].End - doc.Lines[0].Start).TotalMilliseconds);
        Assert.Equal(4, doc.Lines[0].Units.Count);
        AssertEndChain(doc.Lines[0]);
        Assert.Equal(4000, (doc.Lines[1].End - doc.Lines[1].Start).TotalMilliseconds);
        AssertEndChain(doc.Lines[1]);
    }

    [Fact]
    public void Build_SortsOutOfOrderLines_AndKeepsPositiveDuration()
    {
        var doc = new LyricDocumentBuilder().Build("[00:05.00]B\n[00:01.00]A", null, null);

        Assert.Equal("A", doc.Lines[0].Text);
        Assert.True(doc.Lines[0].End > doc.Lines[0].Start);
    }

    [Fact]
    public void Build_PrefersYrcUnitTimes_WithRealEnds()
    {
        var doc = new LyricDocumentBuilder().Build(
            "[00:02.00]LRC text",
            null,
            "[1000,2000](1000,300,0)你(1300,400,0)好");

        var line = Assert.Single(doc.Lines);
        Assert.Equal("你好", line.Text);
        Assert.Equal(TimeSpan.FromMilliseconds(1000), line.Start);
        Assert.Equal(TimeSpan.FromMilliseconds(3000), line.End);
        Assert.Equal(new[] { "你", "好" }, line.Units.Select(unit => unit.Text));
        Assert.Equal(1300, line.Units[1].AppearAt.TotalMilliseconds);
        Assert.Equal(1300, line.Units[0].End.TotalMilliseconds);
        Assert.Equal(1700, line.Units[1].End.TotalMilliseconds);
    }

    [Fact]
    public void Build_YrcEnglishLine_KeepsWordGaps_WithRealEnds()
    {
        var doc = new LyricDocumentBuilder().Build(
            null,
            null,
            "[1000,2000](1000,300,0)Hello (1300,400,0)world (1700,400,0)again");

        var line = Assert.Single(doc.Lines);
        Assert.Equal("Hello world again", line.Text);
        Assert.Equal(new[] { false, true, true }, line.Units.Select(unit => unit.SpaceBefore));
        Assert.Equal(new[] { 1300.0, 1700.0, 2100.0 }, line.Units.Select(unit => unit.End.TotalMilliseconds).ToArray());
    }

    [Fact]
    public void Build_YrcUnitWithPunctuation_SplitsIntoItsOwnTimedUnit_InsideUnitWindow()
    {
        var doc = new LyricDocumentBuilder().Build(
            null,
            null,
            "[1000,2000](1000,300,0)Hello, (1300,400,0)world");

        var line = Assert.Single(doc.Lines);
        Assert.Equal("Hello, world", line.Text);
        Assert.Equal(new[] { "Hello", ",", "world" }, line.Units.Select(unit => unit.Text));
        Assert.Equal(1000, line.Units[0].AppearAt.TotalMilliseconds);
        Assert.Equal(1150, line.Units[1].AppearAt.TotalMilliseconds);
        Assert.Equal(1300, line.Units[2].AppearAt.TotalMilliseconds);
        Assert.False(line.Units[1].SpaceBefore);
        Assert.True(line.Units[2].SpaceBefore);

        // Fragments stay inside the owning unit's [Start, End] window: Hello and
        // its comma share [1000, 1300]; the comma chains to the window end,
        // world ends at 1300 + 400.
        Assert.Equal(1150, line.Units[0].End.TotalMilliseconds);
        Assert.Equal(1300, line.Units[1].End.TotalMilliseconds);
        Assert.Equal(1700, line.Units[2].End.TotalMilliseconds);
    }

    [Fact]
    public void Build_JsonOnlyYrc_FallsBackToLrc()
    {
        var yrc = "{\"t\":0,\"c\":[{\"tx\":\"一二三四\"}]}\n{\"t\":2000,\"c\":[{\"tx\":\"五六\"}]}";

        var doc = new LyricDocumentBuilder().Build("[00:01.00]LRC line", null, yrc);

        var line = Assert.Single(doc.Lines);
        Assert.Equal("LRC line", line.Text);
        AssertEndChain(line);
    }

    [Fact]
    public void Build_YrcTextLineWithoutUnits_DistributesUniformly()
    {
        var doc = new LyricDocumentBuilder().Build(null, null, "[1000,2000]你好世界");

        var line = Assert.Single(doc.Lines);
        Assert.Equal(4, line.Units.Count);
        AssertEndChain(line);
    }

    [Fact]
    public void Build_MixedYrcSample_ParsesRealWordIntervals()
    {
        var doc = new LyricDocumentBuilder().Build(null, null, MixedYrc);

        Assert.Equal(2, doc.Lines.Count);
        var line = doc.Lines[0];
        Assert.Equal(TimeSpan.FromMilliseconds(25580), line.Start);
        Assert.Equal(TimeSpan.FromMilliseconds(28780), line.End);
        Assert.Equal("背靠在树枝上", line.Text);

        var appearAt = line.Units.Select(unit => unit.AppearAt.TotalMilliseconds).ToArray();
        var ends = line.Units.Select(unit => unit.End.TotalMilliseconds).ToArray();
        Assert.Equal(new[] { 25580.0, 25940.0, 26300.0, 26590.0, 27260.0, 27640.0 }, appearAt);
        Assert.Equal(new[] { 25940.0, 26300.0, 26590.0, 27260.0, 27640.0, 28780.0 }, ends);
    }

    [Fact]
    public void Build_YrcUnitMissingDuration_EndFallsBackToNextStart()
    {
        var doc = new LyricDocumentBuilder().Build(
            null,
            null,
            "[1000,2000](1000,0,0)你(1300,400,0)好");

        var line = Assert.Single(doc.Lines);
        Assert.Equal(1300, line.Units[0].End.TotalMilliseconds);
        Assert.Equal(1700, line.Units[1].End.TotalMilliseconds);
    }

    [Fact]
    public void Build_YrcLastUnitMissingDuration_EndFallsBackToLineEnd()
    {
        var doc = new LyricDocumentBuilder().Build(
            null,
            null,
            "[1000,2000](1000,300,0)你(1300,0,0)好");

        var line = Assert.Single(doc.Lines);
        Assert.Equal(1300, line.Units[0].End.TotalMilliseconds);
        Assert.Equal(3000, line.Units[1].End.TotalMilliseconds);
    }

    [Fact]
    public void Build_YrcRepeatedUnitTimestamps_KeepPositiveLineEnd()
    {
        var doc = new LyricDocumentBuilder().Build(
            null,
            null,
            "[1000,2000](1000,300,0)你(1000,0,0)好");

        var line = Assert.Single(doc.Lines);
        Assert.True(line.End > line.Start);
        Assert.Equal(TimeSpan.FromMilliseconds(1300), line.Units[0].End);
        Assert.Equal(TimeSpan.FromMilliseconds(3000), line.Units[1].End);
    }

    [Fact]
    public void Build_EmptyInputs_ReturnsEmptyDocument()
    {
        Assert.Empty(new LyricDocumentBuilder().Build(null, null, null).Lines);
        Assert.Empty(new LyricDocumentBuilder().Build(string.Empty, "  ", string.Empty).Lines);
    }

    [Fact]
    public void Build_IgnoresTranslationOnlyLines()
    {
        var doc = new LyricDocumentBuilder().Build(
            "[00:01.00]你好",
            "[00:01.00]Hello\n[00:05.00]Orphan",
            null);

        var line = Assert.Single(doc.Lines);
        Assert.Equal("Hello", line.Translation);
    }

    [Fact]
    public void Build_ZeroDurationYrcLine_UsesNextStart()
    {
        var doc = new LyricDocumentBuilder().Build(
            null,
            null,
            "[1000,0](1000,300,0)你\n[2500,1000](2500,300,0)好");

        Assert.Equal(TimeSpan.FromMilliseconds(2500), doc.Lines[0].End);
        Assert.Equal(TimeSpan.FromMilliseconds(3500), doc.Lines[1].End);
    }

    [Fact]
    public void Build_ZeroDurationLastYrcLine_FallsBackToOneSecond()
    {
        var doc = new LyricDocumentBuilder().Build(null, null, "[1000,0](1000,300,0)你");

        Assert.Equal(TimeSpan.FromMilliseconds(2000), doc.Lines[0].End);
    }

    [Fact]
    public void Build_WhitespaceOnlyYrc_FallsBackToLrc()
    {
        var doc = new LyricDocumentBuilder().Build("[00:01.00]LRC line", null, "[1000,2000]   ");

        var line = Assert.Single(doc.Lines);
        Assert.Equal("LRC line", line.Text);
    }

    [Fact]
    public void Build_DuplicateTimestamps_KeepPositiveDurations()
    {
        var doc = new LyricDocumentBuilder().Build("[00:01.00]A\n[00:01.00]B", null, null);

        Assert.Equal(2, doc.Lines.Count);
        Assert.All(doc.Lines, line => Assert.True(line.End > line.Start));
    }

    [Fact]
    public void Build_ZeroDurationYrcLine_NextStartNotLater_FallsBackToOneSecond()
    {
        var doc = new LyricDocumentBuilder().Build(
            null,
            null,
            "[1000,0](1000,300,0)你\n[1000,1000](1000,300,0)好");

        Assert.Equal(TimeSpan.FromMilliseconds(2000), doc.Lines[0].End);
        Assert.Equal(TimeSpan.FromMilliseconds(2000), doc.Lines[1].End);
    }

    [Fact]
    public void Build_LineOverUnitCap_CapsAnimationUnits_KeepsFullTextAndEnd()
    {
        var text = new string('字', 100);
        var doc = new LyricDocumentBuilder().Build($"[00:01.00]{text}", null, null);

        var line = Assert.Single(doc.Lines);
        Assert.Equal(text, line.Text);
        Assert.Equal(LyricDocumentBuilder.MaxUnitsPerLine, line.Units.Count);
        Assert.Equal(text, string.Concat(line.Units.Select(unit => unit.Text)));

        // Capping merges the overflow into the last kept unit and preserves that
        // unit's resolved End (the 80th unit's original end).
        var uncapped = UnitTiming.Distribute(
            TimeSpan.FromSeconds(1),
            TimeSpan.FromSeconds(5),
            LyricUnitSplitter.Split(text));
        Assert.Equal(uncapped[LyricDocumentBuilder.MaxUnitsPerLine - 1].End, line.Units[^1].End);
    }

    [Fact]
    public void Build_Krc_UsesRealWordTimes()
    {
        var doc = new LyricDocumentBuilder().Build(
            "[00:02.00]LRC text",
            null,
            "[1000,2000]<0,300,0>你<300,400,0>好",
            WordFormat.Krc);

        var line = Assert.Single(doc.Lines);
        Assert.Equal("你好", line.Text);
        Assert.Equal(TimeSpan.FromMilliseconds(1000), line.Start);
        Assert.Equal(TimeSpan.FromMilliseconds(3000), line.End);
        Assert.Equal(new[] { 1000.0, 1300.0 }, line.Units.Select(unit => unit.AppearAt.TotalMilliseconds).ToArray());
        Assert.Equal(new[] { 1300.0, 1700.0 }, line.Units.Select(unit => unit.End.TotalMilliseconds).ToArray());
    }

    [Fact]
    public void Build_KrcParseFailure_FallsBackToLrc()
    {
        var doc = new LyricDocumentBuilder().Build(
            "[00:01.00]LRC line",
            null,
            "garbage not a krc line",
            WordFormat.Krc);

        var line = Assert.Single(doc.Lines);
        Assert.Equal("LRC line", line.Text);
    }

    [Fact]
    public void Build_KrcMetadataOnly_FallsBackToLrc()
    {
        var doc = new LyricDocumentBuilder().Build(
            "[00:01.00]LRC line",
            null,
            "[ti:歌名]\n[ar:歌手]\n[offset:0]",
            WordFormat.Krc);

        var line = Assert.Single(doc.Lines);
        Assert.Equal("LRC line", line.Text);
    }

    private static void AssertEndChain(LyricLine line)
    {
        for (var i = 0; i < line.Units.Count - 1; i++)
        {
            Assert.Equal(line.Units[i + 1].AppearAt, line.Units[i].End);
        }

        Assert.Equal(line.End, line.Units[^1].End);
    }
}
