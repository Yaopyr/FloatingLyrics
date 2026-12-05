namespace FloatingLyrics.App.Overlay.Rendering;

/// <summary>
/// Decides whether a reclaim's before/after frame timing shows a composition
/// regression that should disable working-set trimming while lyrics are visible.
/// </summary>
internal static class ReclaimTrimPolicy
{
    internal const double MaxAllowedMaxMs = 33;
    internal const double MaxAllowedAverageMs = 8;

    internal static bool ShouldDisableTrim(FrameTiming before, FrameTiming after)
    {
        // A dirty before-window means the content was already heavy, so the
        // after-window cannot be attributed to the reclaim.
        return after.Count > 0
            && (after.MaxMs > MaxAllowedMaxMs || after.AverageMs > MaxAllowedAverageMs)
            && before.MaxMs <= MaxAllowedMaxMs
            && before.AverageMs <= MaxAllowedAverageMs;
    }
}
