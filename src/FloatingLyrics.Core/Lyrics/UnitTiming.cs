namespace FloatingLyrics.Core.Lyrics;

public static class UnitTiming
{
    private const double MinIntervalMilliseconds = 80;
    private const double MaxIntervalMilliseconds = 500;
    private const double EndGuardMilliseconds = 50;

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
            return PlaceAllAtStart(start, units);
        }

        var count = units.Count;
        var duration = (end - start).TotalMilliseconds;
        var interval = Math.Clamp(duration / count, MinIntervalMilliseconds, MaxIntervalMilliseconds);

        var available = Math.Max(0, duration - EndGuardMilliseconds);
        if ((count - 1) * interval > available)
        {
            interval = available / (count - 1);
        }

        var result = new List<LyricUnit>(count);
        for (var i = 0; i < count; i++)
        {
            var offsetTicks = (long)(i * interval * TimeSpan.TicksPerMillisecond);
            result.Add(new LyricUnit(units[i].Text, start + TimeSpan.FromTicks(offsetTicks), units[i].SpaceBefore));
        }

        return result;
    }

    private static IReadOnlyList<LyricUnit> PlaceAllAtStart(TimeSpan start, IReadOnlyList<LyricUnitDraft> units)
    {
        var result = new List<LyricUnit>(units.Count);
        foreach (var unit in units)
        {
            result.Add(new LyricUnit(unit.Text, start, unit.SpaceBefore));
        }

        return result;
    }
}
