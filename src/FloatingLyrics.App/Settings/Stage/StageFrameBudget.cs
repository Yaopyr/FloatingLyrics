namespace FloatingLyrics.App.Settings.Stage;

/// <summary>
/// Frame budget policy from design doc section 8.4. A stage frame should cost at
/// most 8 ms on the UI thread; when the previous frame (or the smoothed average)
/// exceeded that, the next frame composites only the line with the greatest
/// change so the desktop overlay's 16 ms clock is not starved.
/// </summary>
internal static class StageFrameBudget
{
    /// <summary>Target UI-thread cost of one stage frame.</summary>
    internal const double BudgetMilliseconds = 8.0;

    /// <summary>Weight of the newest sample in the smoothed frame cost.</summary>
    internal const double SmoothingFactor = 0.2;

    /// <summary>
    /// True when the last frame or the smoothed average is over the budget and
    /// the next frame should composite only the most changed line.
    /// </summary>
    internal static bool ShouldDegrade(double lastFrameMs, double smoothedMs) =>
        lastFrameMs > BudgetMilliseconds || smoothedMs > BudgetMilliseconds;

    /// <summary>
    /// Exponential moving average of the frame cost. The first sample seeds the
    /// average instead of being blended with zero.
    /// </summary>
    internal static double Smooth(double previousSmoothedMs, double frameMs) =>
        previousSmoothedMs <= 0
            ? frameMs
            : previousSmoothedMs * (1 - SmoothingFactor) + frameMs * SmoothingFactor;
}
