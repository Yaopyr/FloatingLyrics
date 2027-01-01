namespace FloatingLyrics.Core.Lyrics;

public class KrcParserTests
{
    // Decrypted snapshot (id 699230137) first two timed lines plus metadata.
    private const string Sample = """
[ti:晴天 (DJ 阿若版)]
[ar:周杰伦、DJ阿若]
[al:]
[by:krc转qrc工具]
[offset:0]
[1277,1914]<0,230,0>为<230,169,0>你<399,200,0>翘<599,297,0>课<896,256,0>的<1152,201,0>那<1353,392,0>一<1745,169,0>天
[2673,2037]<0,213,0>花<213,194,0>落<407,302,0>的<709,444,0>那<1153,390,0>一<1543,494,0>天
[4910,1572]<0,197,0>教<197,212,0>室<409,239,0>的<648,348,0>那<996,324,0>一<1320,252,0>间
""";

    [Fact]
    public void TryParse_SkipsMetadataLines_ParsesTimedLines()
    {
        var lines = KrcParser.TryParse(Sample);

        Assert.NotNull(lines);
        Assert.Equal(3, lines!.Count);
    }

    [Fact]
    public void TryParse_ConvertsRelativeOffsets_ToAbsoluteTimes()
    {
        var lines = KrcParser.TryParse(Sample)!;

        var first = lines[0];
        Assert.Equal(TimeSpan.FromMilliseconds(1277), first.Start);
        Assert.Equal(TimeSpan.FromMilliseconds(3191), first.End);
        Assert.Equal("为你翘课的那一天", first.Text);
        Assert.Equal(
            new[] { 1277.0, 1507.0, 1676.0, 1876.0, 2173.0, 2429.0, 2630.0, 3022.0 },
            first.Units.Select(unit => unit.AppearAt.TotalMilliseconds).ToArray());
        Assert.Equal(
            new[] { 230.0, 169.0, 200.0, 297.0, 256.0, 201.0, 392.0, 169.0 },
            first.Units.Select(unit => unit.Duration!.Value.TotalMilliseconds).ToArray());

        var second = lines[1];
        Assert.Equal(TimeSpan.FromMilliseconds(2673), second.Start);
        Assert.Equal(TimeSpan.FromMilliseconds(4710), second.End);
        Assert.Equal("花落的那一天", second.Text);

        var third = lines[2];
        Assert.Equal(TimeSpan.FromMilliseconds(4910), third.Start);
        Assert.Equal(TimeSpan.FromMilliseconds(6482), third.End);
        Assert.Equal(
            new[] { 4910.0, 5107.0, 5319.0, 5558.0, 5906.0, 6230.0 },
            third.Units.Select(unit => unit.AppearAt.TotalMilliseconds).ToArray());
    }

    [Fact]
    public void TryParse_EmptyOrBlank_ReturnsEmpty()
    {
        Assert.Empty(KrcParser.TryParse(null)!);
        Assert.Empty(KrcParser.TryParse("")!);
        Assert.Empty(KrcParser.TryParse("   \n")!);
    }

    [Fact]
    public void TryParse_DirtyNonEmptyLine_ReturnsNull()
    {
        Assert.Null(KrcParser.TryParse("[1000,2000]<0,300,0>你\ngarbage line"));
        Assert.Null(KrcParser.TryParse("not a krc line at all"));
    }

    [Fact]
    public void TryParse_LrcStyleTimestampLine_IsToleratedAndSkipped()
    {
        var lines = KrcParser.TryParse("[00:01.27]为你翘课的那一天\n[1277,1914]<0,230,0>为");

        var line = Assert.Single(lines!);
        Assert.Equal("为", line.Text);
    }

    [Fact]
    public void TryParse_ZeroWordDuration_TreatedAsMissingDuration()
    {
        var line = Assert.Single(
            KrcParser.TryParse("[1000,2000]<0,300,0>你<300,0,0>好")!);

        Assert.Null(line.Units[1].Duration);
        Assert.Equal(300, line.Units[0].Duration!.Value.TotalMilliseconds);
    }
}
