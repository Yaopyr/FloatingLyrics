namespace FloatingLyrics.Core.Lyrics;

public class LyricDocumentBuilderTests
{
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
        Assert.Equal(4000, (doc.Lines[1].End - doc.Lines[1].Start).TotalMilliseconds);
    }

    [Fact]
    public void Build_SortsOutOfOrderLines_AndKeepsPositiveDuration()
    {
        var doc = new LyricDocumentBuilder().Build("[00:05.00]B\n[00:01.00]A", null, null);

        Assert.Equal("A", doc.Lines[0].Text);
        Assert.True(doc.Lines[0].End > doc.Lines[0].Start);
    }

    [Fact]
    public void Build_PrefersYrcUnitTimes()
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
    }

    [Fact]
    public void Build_YrcEnglishLine_KeepsWordGaps()
    {
        var doc = new LyricDocumentBuilder().Build(
            null,
            null,
            "[1000,2000](1000,300,0)Hello (1300,400,0)world (1700,400,0)again");

        var line = Assert.Single(doc.Lines);
        Assert.Equal("Hello world again", line.Text);
        Assert.Equal(new[] { false, true, true }, line.Units.Select(unit => unit.SpaceBefore));
    }

    [Fact]
    public void Build_YrcUnitWithPunctuation_SplitsIntoItsOwnTimedUnit()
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
    }

    [Fact]
    public void Build_YrcJsonWithoutUnits_FallsBackToUniform()
    {
        var yrc = "{\"t\":0,\"c\":[{\"tx\":\"一二三四\"}]}\n{\"t\":2000,\"c\":[{\"tx\":\"五六\"}]}";

        var doc = new LyricDocumentBuilder().Build(null, null, yrc);

        Assert.Equal(2, doc.Lines.Count);
        Assert.Equal(4, doc.Lines[0].Units.Count);
        Assert.Equal(500, (doc.Lines[0].Units[1].AppearAt - doc.Lines[0].Units[0].AppearAt).TotalMilliseconds);
        Assert.Equal(TimeSpan.FromMilliseconds(2000), doc.Lines[0].End);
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
    public void Build_LineOverUnitCap_CapsAnimationUnits_AndKeepsFullText()
    {
        var text = new string('字', 100);
        var doc = new LyricDocumentBuilder().Build($"[00:01.00]{text}", null, null);

        var line = Assert.Single(doc.Lines);
        Assert.Equal(text, line.Text);
        Assert.Equal(LyricDocumentBuilder.MaxUnitsPerLine, line.Units.Count);
        Assert.Equal(text, string.Concat(line.Units.Select(unit => unit.Text)));
    }
}
