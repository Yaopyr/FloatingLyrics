namespace FloatingLyrics.Core.Lyrics;

public class UnitTimingTests
{
    [Fact]
    public void Distribute_Evenly_AndNeverExceedsLineEnd()
    {
        var units = LyricUnitSplitter.Split("一二三四");
        var timed = UnitTiming.Distribute(TimeSpan.FromSeconds(1), TimeSpan.FromSeconds(3), units);
        Assert.Equal(500, (timed[1].AppearAt - timed[0].AppearAt).TotalMilliseconds);
        Assert.True(timed[^1].AppearAt < TimeSpan.FromSeconds(3));
    }

    [Fact]
    public void Distribute_DenseLine_CompressesToStayBeforeEnd()
    {
        var units = LyricUnitSplitter.Split(new string('字', 30));
        var timed = UnitTiming.Distribute(TimeSpan.Zero, TimeSpan.FromSeconds(1), units);
        Assert.True(timed[^1].AppearAt < TimeSpan.FromSeconds(1));
    }

    [Fact]
    public void Distribute_EmptyUnits_ReturnsEmpty()
    {
        var timed = UnitTiming.Distribute(TimeSpan.Zero, TimeSpan.FromSeconds(1), Array.Empty<LyricUnitDraft>());
        Assert.Empty(timed);
    }

    [Fact]
    public void Distribute_StartsAtStart_AndPreservesContent()
    {
        var drafts = new[]
        {
            new LyricUnitDraft("a", false),
            new LyricUnitDraft("b", true),
        };

        var timed = UnitTiming.Distribute(TimeSpan.FromSeconds(2), TimeSpan.FromSeconds(4), drafts);

        Assert.Equal(TimeSpan.FromSeconds(2), timed[0].AppearAt);
        Assert.Equal("a", timed[0].Text);
        Assert.False(timed[0].SpaceBefore);
        Assert.Equal("b", timed[1].Text);
        Assert.True(timed[1].SpaceBefore);
    }
}
