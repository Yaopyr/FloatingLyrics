namespace FloatingLyrics.Core.Lyrics;

public class YrcParserTests
{
    [Fact]
    public void TryParse_ReadsTextFormat_WithPerUnitTimes()
    {
        var lines = YrcParser.TryParse("[1000,2000](1000,300,0)你(1300,400,0)好");
        var line = Assert.Single(lines!);
        Assert.Equal(TimeSpan.FromMilliseconds(1000), line.Start);
        Assert.Equal(TimeSpan.FromMilliseconds(2000), line.End - line.Start);
        Assert.Equal(new[] { "你", "好" }, line.Units.Select(u => u.Text));
        Assert.Equal(1300, line.Units[1].AppearAt.TotalMilliseconds);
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
    public void TryParse_ReadsJsonLines_WithoutUnitTimes()
    {
        var json = "{\"t\":0,\"c\":[{\"tx\":\"作词: \"},{\"tx\":\"张三\"}]}\n{\"t\":1000,\"c\":[{\"tx\":\"你好\"}]}";
        var lines = YrcParser.TryParse(json);
        Assert.Equal(2, lines!.Count);
        Assert.Equal("作词: 张三", lines[0].Text);
        Assert.Empty(lines[0].Units);
    }

    [Fact]
    public void TryParse_ReturnsNull_OnInvalidJson()
    {
        Assert.Null(YrcParser.TryParse("{not json"));
    }

    [Fact]
    public void TryParse_ReturnsEmptyForBlank()
    {
        Assert.Empty(YrcParser.TryParse(null)!);
        Assert.Empty(YrcParser.TryParse("   ")!);
    }

    [Fact]
    public void TryParse_JsonLines_EndUsesNextStart()
    {
        var json = "{\"t\":0,\"c\":[{\"tx\":\"a\"}]}\n{\"t\":1000,\"c\":[{\"tx\":\"b\"}]}";
        var lines = YrcParser.TryParse(json)!;
        Assert.Equal(2, lines.Count);
        Assert.Equal(TimeSpan.FromMilliseconds(1000), lines[0].End);
        Assert.Equal(TimeSpan.FromMilliseconds(5000), lines[1].End);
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
}
