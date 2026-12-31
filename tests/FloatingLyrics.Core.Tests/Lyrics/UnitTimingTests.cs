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
        AssertEndChain(timed, TimeSpan.FromSeconds(3));
    }

    [Fact]
    public void Distribute_DenseLine_CompressesToStayBeforeEnd()
    {
        var units = LyricUnitSplitter.Split(new string('字', 30));
        var timed = UnitTiming.Distribute(TimeSpan.Zero, TimeSpan.FromSeconds(1), units);
        Assert.True(timed[^1].AppearAt < TimeSpan.FromSeconds(1));
        Assert.True(timed[^1].End <= TimeSpan.FromSeconds(1));
    }

    [Fact]
    public void Distribute_SingleUnit_IsPlacedAtStart_EndsAtLineEnd()
    {
        var drafts = new[] { new LyricUnitDraft("x", false) };

        var timed = UnitTiming.Distribute(TimeSpan.FromSeconds(1), TimeSpan.FromSeconds(5), drafts);

        var unit = Assert.Single(timed);
        Assert.Equal(TimeSpan.FromSeconds(1), unit.AppearAt);
        Assert.Equal(TimeSpan.FromSeconds(5), unit.End);
    }

    [Fact]
    public void Distribute_NonPositiveDuration_PlacesUnitsAtStart()
    {
        var units = LyricUnitSplitter.Split("一二");

        var timed = UnitTiming.Distribute(TimeSpan.FromSeconds(2), TimeSpan.FromSeconds(2), units);

        Assert.Equal(2, timed.Count);
        Assert.All(timed, unit => Assert.Equal(TimeSpan.FromSeconds(2), unit.AppearAt));
        Assert.Equal(TimeSpan.FromSeconds(2), timed[0].End);
        Assert.Equal(TimeSpan.FromSeconds(2), timed[^1].End);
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
        AssertEndChain(timed, TimeSpan.FromSeconds(4));
    }

    [Fact]
    public void Distribute_LongLine_IsNotCappedAtFiveHundredMs()
    {
        // LRC degraded path: the 500 ms upper bound was removed; a long line with
        // few units keeps its even interval instead of being squeezed.
        var drafts = new[]
        {
            new LyricUnitDraft("a", false),
            new LyricUnitDraft("b", true),
        };

        var timed = UnitTiming.Distribute(TimeSpan.Zero, TimeSpan.FromSeconds(4), drafts);

        Assert.Equal(2000, (timed[1].AppearAt - timed[0].AppearAt).TotalMilliseconds);
        AssertEndChain(timed, TimeSpan.FromSeconds(4));
    }

    private static void AssertEndChain(IReadOnlyList<LyricUnit> timed, TimeSpan lineEnd)
    {
        for (var i = 0; i < timed.Count - 1; i++)
        {
            Assert.Equal(timed[i + 1].AppearAt, timed[i].End);
        }

        Assert.Equal(lineEnd, timed[^1].End);
    }
}
