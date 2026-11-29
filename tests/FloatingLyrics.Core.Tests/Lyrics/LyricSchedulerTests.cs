namespace FloatingLyrics.Core.Lyrics;

public class LyricSchedulerTests
{
    [Fact]
    public void Tick_ShowsLineAndDueUnits_WithoutDuplicates()
    {
        var scheduler = new LyricScheduler();
        scheduler.Load(CreateTwoLineDocument(), maxVisibleLines: 2);

        Assert.Empty(scheduler.Tick(TimeSpan.FromSeconds(0.9)));

        var events = scheduler.Tick(TimeSpan.FromSeconds(1.2));
        Assert.Contains(events, e => e.Kind == LyricEventKind.LineShown && e.LineIndex == 0);
        Assert.Contains(events, e => e.Kind == LyricEventKind.UnitShown && e.LineIndex == 0 && e.UnitIndex == 0);
        Assert.DoesNotContain(events, e => e.Kind == LyricEventKind.UnitShown && e.UnitIndex == 1);

        Assert.Empty(scheduler.Tick(TimeSpan.FromSeconds(1.2)));
    }

    [Fact]
    public void Tick_ShowsSecondLine_AndEvictsOldest()
    {
        var line0 = Line(1, 3, ("a", 1.0), ("b", 2.0));
        var line1 = Line(3, 5, ("c", 3.0), ("d", 4.0));
        var line2 = Line(5, 7, ("e", 5.0), ("f", 6.0));
        var scheduler = new LyricScheduler();
        scheduler.Load(new LyricDocument(new[] { line0, line1, line2 }), maxVisibleLines: 2);

        scheduler.Tick(TimeSpan.FromSeconds(1.1));
        scheduler.Tick(TimeSpan.FromSeconds(3.1));
        var events = scheduler.Tick(TimeSpan.FromSeconds(5.1));

        var hiddenIndex = events.ToList().FindIndex(
            e => e.Kind == LyricEventKind.LineHidden && e.LineIndex == 0);
        var shownIndex = events.ToList().FindIndex(
            e => e.Kind == LyricEventKind.LineShown && e.LineIndex == 2);

        Assert.True(hiddenIndex >= 0, "expected LineHidden(0)");
        Assert.True(shownIndex >= 0, "expected LineShown(2)");
        Assert.True(hiddenIndex < shownIndex, "LineHidden(0) must precede LineShown(2)");
        Assert.Equal(new[] { 1, 2 }, scheduler.VisibleLineIndices);
    }

    [Fact]
    public void LineIndexAt_ReturnsCurrentVisibleLine()
    {
        var scheduler = new LyricScheduler();
        scheduler.Load(CreateTwoLineDocument(), maxVisibleLines: 1);

        Assert.Equal(-1, scheduler.LineIndexAt(TimeSpan.FromSeconds(0.2)));
        Assert.Equal(0, scheduler.LineIndexAt(TimeSpan.FromSeconds(1.2)));
        Assert.Equal(1, scheduler.LineIndexAt(TimeSpan.FromSeconds(4.2)));
    }

    [Fact]
    public void Seek_Backward_ResetsAndReplaysCurrentLineWithoutAnimation()
    {
        var scheduler = new LyricScheduler();
        scheduler.Load(CreateTwoLineDocument(), maxVisibleLines: 2);
        scheduler.Tick(TimeSpan.FromSeconds(4.6));

        var events = scheduler.Seek(TimeSpan.FromSeconds(2.1));

        Assert.Equal(LyricEventKind.Reset, events[0].Kind);
        Assert.Contains(events, e => e.Kind == LyricEventKind.LineShown && e.LineIndex == 0 && !e.Animate);
        Assert.Contains(events, e => e.Kind == LyricEventKind.UnitShown && e.LineIndex == 0 && e.UnitIndex == 0 && !e.Animate);
        Assert.Contains(events, e => e.Kind == LyricEventKind.UnitShown && e.LineIndex == 0 && e.UnitIndex == 1 && !e.Animate);
    }

    [Fact]
    public void Seek_BeforeFirstLine_OnlyResets()
    {
        var scheduler = new LyricScheduler();
        scheduler.Load(CreateTwoLineDocument(), maxVisibleLines: 2);
        scheduler.Tick(TimeSpan.FromSeconds(1.1));

        var events = scheduler.Seek(TimeSpan.FromSeconds(0.5));

        var single = Assert.Single(events);
        Assert.Equal(LyricEventKind.Reset, single.Kind);
        Assert.Empty(scheduler.VisibleLineIndices);
    }

    [Fact]
    public void Load_FarAhead_ShowsOnlyCurrentLine()
    {
        var scheduler = new LyricScheduler();
        scheduler.Load(CreateTwoLineDocument(), maxVisibleLines: 2);

        var events = scheduler.Tick(TimeSpan.FromSeconds(4.1));

        Assert.DoesNotContain(events, e => e.Kind == LyricEventKind.LineShown && e.LineIndex == 0);
        Assert.Contains(events, e => e.Kind == LyricEventKind.LineShown && e.LineIndex == 1);
        Assert.Equal(new[] { 1 }, scheduler.VisibleLineIndices);
    }

    [Fact]
    public void Clear_EmitsResetOnce()
    {
        var scheduler = new LyricScheduler();
        scheduler.Load(CreateTwoLineDocument(), maxVisibleLines: 2);
        scheduler.Tick(TimeSpan.FromSeconds(1.1));

        var first = scheduler.Clear();
        Assert.Single(first);
        Assert.Equal(LyricEventKind.Reset, first[0].Kind);
        Assert.Empty(scheduler.VisibleLineIndices);

        var second = scheduler.Clear();
        Assert.Single(second);
        Assert.Equal(LyricEventKind.Reset, second[0].Kind);
    }

    private static LyricDocument CreateTwoLineDocument() => new(new[]
    {
        Line(1, 3, ("一", 1.0), ("二", 1.5)),
        Line(3, 5, ("三", 3.5), ("四", 4.0)),
    });

    private static LyricLine Line(double start, double end, params (string Text, double AppearAt)[] units) =>
        new(
            TimeSpan.FromSeconds(start),
            TimeSpan.FromSeconds(end),
            string.Concat(units.Select(u => u.Text)),
            null,
            units.Select(u => new LyricUnit(u.Text, TimeSpan.FromSeconds(u.AppearAt), false)).ToArray());
}
