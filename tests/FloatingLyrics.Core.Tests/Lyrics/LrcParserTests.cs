namespace FloatingLyrics.Core.Lyrics;

public class LrcParserTests
{
    [Fact]
    public void Parse_ExpandsMultipleTimestamps_AndSorts()
    {
        var lines = LrcParser.Parse("[00:03.00]世界\n[00:01.50][00:05.25]你好\n[ar:某人]\n[]");
        Assert.Equal(3, lines.Count);
        Assert.Equal(TimeSpan.FromMilliseconds(1500), lines[0].Time);
        Assert.Equal("你好", lines[0].Text);
        Assert.Equal(TimeSpan.FromMilliseconds(5250), lines[2].Time);
    }

    [Fact]
    public void Parse_SupportsMillisecondPrecision()
    {
        var line = Assert.Single(LrcParser.Parse("[01:02.345]abc"));
        Assert.Equal(TimeSpan.FromMilliseconds(62345), line.Time);
    }

    [Fact]
    public void Parse_IgnoresMetadataAndEmptyText()
    {
        var lines = LrcParser.Parse("[ar:某人]\n[ti:标题]\n[00:01.00]   \n[by:]\n[]");
        Assert.Empty(lines);
    }

    [Fact]
    public void Parse_DoesNotThrowOnMalformedInput()
    {
        var lines = LrcParser.Parse("[00:01.00]ok\n[bad:timestamp\n[99]junk\n[:\nnot a timestamp");
        var line = Assert.Single(lines);
        Assert.Equal("ok", line.Text);
    }

    [Fact]
    public void Parse_HandlesEmptyInput()
    {
        Assert.Empty(LrcParser.Parse(null));
        Assert.Empty(LrcParser.Parse(""));
        Assert.Empty(LrcParser.Parse("   \r\n  "));
    }
}
