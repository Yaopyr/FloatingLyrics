namespace FloatingLyrics.App.Settings.Controls;

/// <summary>
/// Pure rounding helpers shared by <see cref="SliderRow"/>. A step of zero (or
/// less) keeps the slider continuous, so every helper returns the value as-is.
/// </summary>
public static class SliderStep
{
    /// <summary>Rounds <paramref name="value"/> to the nearest multiple of <paramref name="step"/>.</summary>
    public static double Round(double value, double step)
    {
        if (step <= 0)
        {
            return value;
        }

        return Math.Round(value / step) * step;
    }

    /// <summary>
    /// Rounds to <paramref name="step"/> and then clamps to the
    /// [minimum, maximum] range; reversed bounds are normalised the same way
    /// <see cref="SliderRow"/> does.
    /// </summary>
    public static double Snap(double value, double minimum, double maximum, double step)
    {
        var rounded = Round(value, step);
        var lower = Math.Min(minimum, maximum);
        var upper = Math.Max(minimum, maximum);
        return Math.Clamp(rounded, lower, upper);
    }
}
