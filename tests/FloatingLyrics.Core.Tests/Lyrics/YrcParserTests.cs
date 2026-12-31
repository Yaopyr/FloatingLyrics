namespace FloatingLyrics.Core.Lyrics;

public class YrcParserTests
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
    public void TryParse_ReadsTextFormat_WithPerUnitTimes()
    {
        var lines = YrcParser.TryParse("[1000,2000](1000,300,0)你(1300,400,0)好");
        var line = Assert.Single(lines!);
        Assert.Equal(TimeSpan.FromMilliseconds(1000), line.Start);
        Assert.Equal(TimeSpan.FromMilliseconds(2000), line.End - line.Start);
        Assert.Equal(new[] { "你", "好" }, line.Units.Select(u => u.Text));
        Assert.Equal(1300, line.Units[1].AppearAt.TotalMilliseconds);
        Assert.Equal(300, line.Units[0].Duration!.Value.TotalMilliseconds);
        Assert.Equal(400, line.Units[1].Duration!.Value.TotalMilliseconds);
    }

    [Fact]
    public void TryParse_KeepsWordGapsForEnglish()
    {
        var line = Assert.Single(
            YrcParser.TryParse("[1000,2000](1000,300,0)Hello (1300,300,0)world (1600,300,0)again")!);

        Assert.Equal("Hello world again", line.Text);
        Assert.Equal(new[] { "Hello", "world", "again" }, line.Units.Select(u => u.Text));
        Assert.Equal(new[] { false, true, true }, line.Units.Select(u => u.SpaceBefore));
    }

    [Fact]
    public void TryParse_MixedDocument_SkipsJsonLines_ParsesTextLines()
    {
        var lines = YrcParser.TryParse(MixedYrc)!;

        Assert.Equal(2, lines.Count);
        var line = lines[0];
        Assert.Equal(TimeSpan.FromMilliseconds(25580), line.Start);
        Assert.Equal(TimeSpan.FromMilliseconds(28780), line.End);
        Assert.Equal("背靠在树枝上", line.Text);
        Assert.Equal(
            new[] { 25580.0, 25940.0, 26300.0, 26590.0, 27260.0, 27640.0 },
            line.Units.Select(u => u.AppearAt.TotalMilliseconds).ToArray());
        Assert.Equal(
            new[] { 360.0, 360.0, 290.0, 670.0, 380.0, 1140.0 },
            line.Units.Select(u => u.Duration!.Value.TotalMilliseconds).ToArray());

        Assert.Equal(TimeSpan.FromMilliseconds(29760), lines[1].Start);
    }

    [Fact]
    public void TryParse_DirtyNonEmptyLine_ReturnsNull()
    {
        Assert.Null(YrcParser.TryParse("[1000,2000](1000,300,0)你\ngarbage line"));
        Assert.Null(YrcParser.TryParse("not a yrc line at all"));
    }

    [Fact]
    public void TryParse_ReturnsNull_OnInvalidJson()
    {
        Assert.Null(YrcParser.TryParse("{not json"));
        Assert.Null(YrcParser.TryParse("{\"t\":1000000000000000000,\"c\":[{\"tx\":\"a\"}]}"));
    }

    [Fact]
    public void TryParse_JsonOnlyDocument_ReturnsEmpty_ForLineLevelFallback()
    {
        var json = "{\"t\":0,\"c\":[{\"tx\":\"作词: \"},{\"tx\":\"张三\"}]}\n{\"t\":1000,\"c\":[{\"tx\":\"你好\"}]}";
        Assert.Empty(YrcParser.TryParse(json)!);
    }

    [Fact]
    public void TryParse_ReturnsEmptyForBlank()
    {
        Assert.Empty(YrcParser.TryParse(null)!);
        Assert.Empty(YrcParser.TryParse("   ")!);
    }

    [Fact]
    public void TryParse_ReturnsNull_OnOversizedNumbers()
    {
        Assert.Null(YrcParser.TryParse("[1000000000000000000,2000](1000,300,0)你"));
        Assert.Null(YrcParser.TryParse("[1000,2000](1000000000000000000,300,0)你"));
        Assert.Null(YrcParser.TryParse("{\"t\":1000000000000000000,\"c\":[{\"tx\":\"a\"}]}"));
    }

    [Fact]
    public void TryParse_ZeroLineDuration_PreservesExplicitEnd()
    {
        var line = Assert.Single(YrcParser.TryParse("[1000,0](1000,300,0)你")!);
        Assert.Equal(TimeSpan.FromMilliseconds(1000), line.Start);
        Assert.Equal(TimeSpan.FromMilliseconds(1000), line.End);
    }

    [Fact]
    public void TryParse_ZeroWordDuration_IsMissingDuration()
    {
        var line = Assert.Single(YrcParser.TryParse("[1000,2000](1000,0,0)你(1300,400,0)好")!);
        Assert.Null(line.Units[0].Duration);
        Assert.Equal(400, line.Units[1].Duration!.Value.TotalMilliseconds);
    }
}
