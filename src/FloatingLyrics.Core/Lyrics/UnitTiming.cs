namespace FloatingLyrics.Core.Lyrics;

public static class UnitTiming
{
    private const double MinIntervalMilliseconds = 80;
    private const double EndGuardMilliseconds = 50;

    /// <summary>
    /// Distributes draft units evenly across the window [<paramref name="start"/>,
    /// <paramref name="end"/>] (the LRC degraded path, or fragments split out of
    /// one YRC unit). There is no upper bound on the interval any more; the 80 ms
    /// lower bound and the 50 ms end guard are kept. Each unit carries an
    /// <see cref="LyricUnit.End"/> chained to the next unit's start, with the last
    /// unit ending at the line end.
    /// </summary>
    public static IReadOnlyList<LyricUnit> Distribute(
        TimeSpan start,
        TimeSpan end,
        IReadOnlyList<LyricUnitDraft> units)
    {
        if (units.Count == 0)
        {
            return Array.Empty<LyricUnit>();
        }

        if (units.Count == 1 || end <= start)
        {
            return PlaceAllAtStart(start, end, units);
        }

        var count = units.Count;
        var duration = (end - start).TotalMilliseconds;
        var interval = Math.Max(duration / count, MinIntervalMilliseconds);

        var available = Math.Max(0, duration - EndGuardMilliseconds);
        if ((count - 1) * interval > available)
        {
            interval = available / (count - 1);
        }

        var result = new List<LyricUnit>(count);
        for (var i = 0; i < count; i++)
        {
            var appearAt = start + TimeSpan.FromTicks((long)(i * interval * TimeSpan.TicksPerMillisecond));
            var unitEnd = i + 1 < count
                ? start + TimeSpan.FromTicks((long)((i + 1) * interval * TimeSpan.TicksPerMillisecond))
                : end;
            result.Add(new LyricUnit(units[i].Text, appearAt, units[i].SpaceBefore, unitEnd));
        }

        return result;
    }

    private static IReadOnlyList<LyricUnit> PlaceAllAtStart(
        TimeSpan start,
        TimeSpan end,
        IReadOnlyList<LyricUnitDraft> units)
    {
        var result = new List<LyricUnit>(units.Count);
        for (var i = 0; i < units.Count; i++)
        {
            var unitEnd = i + 1 < units.Count ? start : end;
            result.Add(new LyricUnit(units[i].Text, start, units[i].SpaceBefore, unitEnd));
        }

        return result;
    }
}
