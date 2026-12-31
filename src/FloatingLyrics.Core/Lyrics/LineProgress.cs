namespace FloatingLyrics.Core.Lyrics;

/// <summary>
/// Pure progress math for one lyric line: how much of the line has been sung
/// at a playback position. The line ratio is weighted by each
/// <see cref="LyricUnit"/> character count; within a unit the progress grows
/// linearly over [<see cref="LyricUnit.AppearAt"/>, <see cref="LyricUnit.End"/>].
/// A line without units falls back to a whole-line linear ramp.
/// </summary>
public static class LineProgress
{
    /// <summary>
    /// Sung ratio of the whole line at <paramref name="position"/>, clamped to
    /// [0, 1]. Positions at or before <see cref="LyricLine.Start"/> resolve to
    /// 0; at or after <see cref="LyricLine.End"/> resolve to 1.
    /// </summary>
    public static double Resolve(LyricLine line, TimeSpan position)
    {
        ArgumentNullException.ThrowIfNull(line);

        if (position <= line.Start)
        {
            return 0;
        }

        if (position >= line.End)
        {
            return 1;
        }

        if (line.End <= line.Start)
        {
            return position <= line.Start ? 0 : 1;
        }

        var units = line.Units;
        if (units.Count == 0)
        {
            return Clamp01((position - line.Start).TotalMilliseconds
                / (line.End - line.Start).TotalMilliseconds);
        }

        var totalChars = 0;
        var done = 0.0;
        foreach (var unit in units)
        {
            var chars = Math.Max(1, unit.Text.Length);
            totalChars += chars;
            done += chars * UnitRatio(unit, position);
        }

        return Clamp01(done / totalChars);
    }

    /// <summary>
    /// Local [0, 1] progress of one unit at <paramref name="position"/>. A
    /// zero-duration unit is 0 before its start and instantly 1 at the start.
    /// </summary>
    public static double UnitRatio(LyricUnit unit, TimeSpan position)
    {
        ArgumentNullException.ThrowIfNull(unit);

        if (position < unit.AppearAt)
        {
            return 0;
        }

        var duration = (unit.End - unit.AppearAt).TotalMilliseconds;
        if (duration <= 0)
        {
            // Zero-duration: the unit is unsung before its start, then instantly
            // fully sung at the start instant.
            return 1;
        }

        if (position >= unit.End)
        {
            return 1;
        }

        return Clamp01((position - unit.AppearAt).TotalMilliseconds / duration);
    }

    private static double Clamp01(double value) => Math.Clamp(value, 0, 1);
}
