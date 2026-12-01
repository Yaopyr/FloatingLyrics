using FloatingLyrics.App.Overlay.Rendering;

namespace FloatingLyrics.App.Tests.Overlay;

public class LineWrapTests
{
    [Fact]
    public void Balance_AvoidsTinyLastRow()
    {
        var rows = LineWrap.Balance([6, 6, 6, 6, 1], 12);

        Assert.Equal(3, rows.Count);
        Assert.Equal(2, rows[^1].End - rows[^1].Start);
        Assert.Equal(7, RowWidth([6, 6, 6, 6, 1], rows[^1]));
    }

    [Fact]
    public void Balance_KeepsEveryRowWithinMax()
    {
        var widths = new[] { 8.0, 1, 1, 1, 1 };
        var rows = LineWrap.Balance(widths, 10);

        Assert.Equal(2, rows.Count);
        Assert.All(rows, row => Assert.True(RowWidth(widths, row) <= 10));
    }

    [Fact]
    public void Balance_FitsInOneRow()
    {
        var rows = LineWrap.Balance([3, 3], 10);

        Assert.Single(rows);
        Assert.Equal(new LineRow(0, 2), rows[0]);
    }

    [Fact]
    public void Balance_UsesTheFewestRows()
    {
        var rows = LineWrap.Balance([4, 4, 4, 4, 4], 8);

        Assert.Equal(3, rows.Count);
        Assert.All(rows, row => Assert.True(RowWidth([4, 4, 4, 4, 4], row) <= 8));
    }

    [Fact]
    public void Balance_NoLimitOrEmpty()
    {
        Assert.Single(LineWrap.Balance([5, 5], 0));
        Assert.Empty(LineWrap.Balance([], 10));
        Assert.Single(LineWrap.Balance([5, 5], double.PositiveInfinity));
    }

    [Fact]
    public void Balance_MaxRows_ForcesTwoRows()
    {
        var rows = LineWrap.Balance([4, 4, 4, 4, 4], 8, maxRows: 2);

        Assert.Equal(2, rows.Count);
        Assert.Equal(5, rows[0].End - rows[0].Start + rows[1].End - rows[1].Start);
    }

    [Fact]
    public void Balance_MaxRows_KeepsOneRowWhenItFits()
    {
        Assert.Single(LineWrap.Balance([3, 3], 10, maxRows: 2));
    }

    [Fact]
    public void Balance_MaxRows_BalancesForcedRows()
    {
        var rows = LineWrap.Balance([6, 6, 6, 6, 1], 12, maxRows: 2);
        var widths = new[] { 6.0, 6, 6, 6, 1 };

        Assert.Equal(2, rows.Count);
        Assert.True(RowWidth(widths, rows[0]) >= 12);
        Assert.True(RowWidth(widths, rows[1]) >= 12);
    }

    private static double RowWidth(IReadOnlyList<double> widths, LineRow row)
    {
        var width = 0.0;
        for (var i = row.Start; i < row.End; i++)
        {
            width += widths[i];
        }

        return width;
    }
}
