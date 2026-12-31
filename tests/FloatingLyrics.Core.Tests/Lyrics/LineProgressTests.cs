namespace FloatingLyrics.Core.Lyrics;

public class LineProgressTests
{
    private static readonly TimeSpan LineStart = TimeSpan.FromMilliseconds(1000);
    private static readonly TimeSpan LineEnd = TimeSpan.FromMilliseconds(4000);

    private static LyricLine Line(TimeSpan start, TimeSpan end, params LyricUnit[] units) =>
        new(start, end, string.Concat(units.Select(u => u.Text)), null, units);

    private static LyricUnit Unit(string text, TimeSpan appearAt, TimeSpan end) =>
        new(text, appearAt, false, end);

    [Fact]
    public void PositionAtOrBeforeLineStart_ReturnsZero()
    {
        var line = Line(LineStart, LineEnd, Unit("字", LineStart, LineEnd));

        Assert.Equal(0, LineProgress.Resolve(line, TimeSpan.FromMilliseconds(0)), 9);
        Assert.Equal(0, LineProgress.Resolve(line, LineStart), 9);
    }

    [Fact]
    public void PositionAtOrAfterLineEnd_ReturnsOne()
    {
        var line = Line(LineStart, LineEnd, Unit("字", LineStart, LineEnd));

        Assert.Equal(1, LineProgress.Resolve(line, LineEnd), 9);
        Assert.Equal(1, LineProgress.Resolve(line, TimeSpan.FromMilliseconds(9000)), 9);
    }

    [Fact]
    public void SingleUnit_ProgressIsLinearAcrossTheUnit()
    {
        var line = Line(LineStart, LineEnd, Unit("字", LineStart, LineEnd));

        Assert.Equal(0.5, LineProgress.Resolve(line, TimeSpan.FromMilliseconds(2500)), 9);
    }

    [Fact]
    public void MultipleUnits_ProgressIsWeightedByCharacterCount()
    {
        // Unit 0 carries two characters, unit 1 one. At the boundary the first
        // unit is fully sung, the second has not started, so the line ratio is
        // 2/3.
        var line = Line(
            LineStart,
            LineEnd,
            Unit("AB", LineStart, TimeSpan.FromMilliseconds(2000)),
            Unit("C", TimeSpan.FromMilliseconds(2000), LineEnd));

        Assert.Equal(2.0 / 3.0, LineProgress.Resolve(line, TimeSpan.FromMilliseconds(2000)), 9);
    }

    [Fact]
    public void MultipleUnits_InsideUnitIsLinear()
    {
        var line = Line(
            LineStart,
            LineEnd,
            Unit("AB", LineStart, TimeSpan.FromMilliseconds(2000)),
            Unit("C", TimeSpan.FromMilliseconds(2000), LineEnd));

        // Halfway through the second unit: 2/3 fully done plus half of 1/3.
        Assert.Equal(2.0 / 3.0 + 1.0 / 6.0, LineProgress.Resolve(line, TimeSpan.FromMilliseconds(3000)), 9);
    }

    [Fact]
    public void NoUnits_FallsBackToWholeLineLinear()
    {
        var line = Line(LineStart, LineEnd);

        Assert.Equal(0, LineProgress.Resolve(line, LineStart), 9);
        Assert.Equal(0.5, LineProgress.Resolve(line, TimeSpan.FromMilliseconds(2500)), 9);
        Assert.Equal(1, LineProgress.Resolve(line, LineEnd), 9);
    }

    [Fact]
    public void ZeroDurationUnit_IsZeroBeforeStart_InstantlyOneAtStart()
    {
        var unit = Unit("字", LineStart, LineStart);

        Assert.Equal(0, LineProgress.UnitRatio(unit, TimeSpan.FromMilliseconds(999)), 9);
        Assert.Equal(1, LineProgress.UnitRatio(unit, LineStart), 9);
        Assert.Equal(1, LineProgress.UnitRatio(unit, TimeSpan.FromMilliseconds(2000)), 9);
    }

    [Fact]
    public void UnitRatio_HoldsAtZeroBeforeAndOneAfterTheWindow()
    {
        var unit = Unit("字", TimeSpan.FromMilliseconds(1000), TimeSpan.FromMilliseconds(3000));

        Assert.Equal(0, LineProgress.UnitRatio(unit, TimeSpan.FromMilliseconds(500)), 9);
        Assert.Equal(0.5, LineProgress.UnitRatio(unit, TimeSpan.FromMilliseconds(2000)), 9);
        Assert.Equal(1, LineProgress.UnitRatio(unit, TimeSpan.FromMilliseconds(3000)), 9);
    }
}
