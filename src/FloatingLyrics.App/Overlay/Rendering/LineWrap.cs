namespace FloatingLyrics.App.Overlay.Rendering;

public readonly record struct LineRow(int Start, int End);

/// <summary>
/// Splits a lyric line into rows at unit boundaries. The break points are
/// chosen by dynamic programming to keep the row widths even, so the last row
/// does not end up with a single orphan word or character, while every row
/// still fits the configured width.
/// </summary>
public static class LineWrap
{
    public static IReadOnlyList<LineRow> Balance(
        IReadOnlyList<double> widths,
        double maxRowWidth,
        int maxRows = 0)
    {
        ArgumentNullException.ThrowIfNull(widths);

        if (widths.Count == 0)
        {
            return [];
        }

        if (maxRowWidth <= 0)
        {
            return [new LineRow(0, widths.Count)];
        }

        var total = 0.0;
        var widest = 0.0;
        foreach (var width in widths)
        {
            total += width;
            widest = Math.Max(widest, width);
        }

        if (total <= maxRowWidth)
        {
            return [new LineRow(0, widths.Count)];
        }

        // A single word/character can be wider than a row; let it occupy its
        // own row and leave the final shrink to the font fit.
        var effectiveMax = Math.Max(maxRowWidth, widest);
        var naturalRows = CountRows(widths, effectiveMax);
        if (naturalRows <= 1)
        {
            return [new LineRow(0, widths.Count)];
        }

        // A hard row cap wins over the width cap: the layout is forced into at
        // most maxRows rows, and the caller's font fit shrinks the text if the
        // resulting rows are wider than the configured maximum.
        var rowCount = maxRows > 0 && naturalRows > maxRows
            ? Math.Min(maxRows, widths.Count)
            : naturalRows;
        var dpMaxRowWidth = rowCount < naturalRows ? total : effectiveMax;

        var count = widths.Count;
        var prefix = new double[count + 1];
        for (var i = 0; i < count; i++)
        {
            prefix[i + 1] = prefix[i] + widths[i];
        }

        // cost[k, i] = minimum sum of squared row widths for the first i units
        // in exactly k rows; every row must stay within effectiveMax.
        var cost = new double[rowCount + 1, count + 1];
        var previousBreak = new int[rowCount + 1, count + 1];
        for (var k = 1; k <= rowCount; k++)
        {
            for (var i = 0; i <= count; i++)
            {
                cost[k, i] = double.PositiveInfinity;
            }
        }

        cost[0, 0] = 0;
        for (var i = 1; i <= count; i++)
        {
            cost[0, i] = double.PositiveInfinity;
        }

        for (var k = 1; k <= rowCount; k++)
        {
            for (var i = k; i <= count; i++)
            {
                for (var j = i - 1; j >= k - 1; j--)
                {
                    var rowWidth = prefix[i] - prefix[j];
                    if (rowWidth > dpMaxRowWidth)
                    {
                        break;
                    }

                    var before = cost[k - 1, j];
                    if (double.IsPositiveInfinity(before))
                    {
                        continue;
                    }

                    var candidate = before + rowWidth * rowWidth;
                    if (candidate < cost[k, i])
                    {
                        cost[k, i] = candidate;
                        previousBreak[k, i] = j;
                    }
                }
            }
        }

        if (double.IsPositiveInfinity(cost[rowCount, count]))
        {
            // A defensive fallback; the greedy path used for rowCount always
            // produces a valid partition.
            return BuildRows(widths, dpMaxRowWidth);
        }

        var rows = new List<LineRow>(rowCount);
        var end = count;
        for (var k = rowCount; k > 0; k--)
        {
            var start = previousBreak[k, end];
            rows.Add(new LineRow(start, end));
            end = start;
        }

        rows.Reverse();
        return rows;
    }

    private static int CountRows(IReadOnlyList<double> widths, double maxRowWidth)
    {
        var rows = 1;
        var cursor = 0.0;
        foreach (var width in widths)
        {
            if (cursor > 0 && cursor + width > maxRowWidth)
            {
                rows++;
                cursor = 0;
            }

            cursor += width;
        }

        return rows;
    }

    private static List<LineRow> BuildRows(IReadOnlyList<double> widths, double maxRowWidth)
    {
        var rows = new List<LineRow>();
        var start = 0;
        var cursor = 0.0;
        for (var i = 0; i < widths.Count; i++)
        {
            var width = widths[i];
            if (cursor > 0 && cursor + width > maxRowWidth)
            {
                rows.Add(new LineRow(start, i));
                start = i;
                cursor = 0;
            }

            cursor += width;
        }

        rows.Add(new LineRow(start, widths.Count));
        return rows;
    }
}
