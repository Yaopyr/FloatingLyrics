namespace FloatingLyrics.App.Overlay.Rendering;

/// <summary>
/// Pure easing curves that numerically match the WPF easing classes used by the
/// former storyboard animations, so the timeline can drive the same motion.
/// </summary>
public static class WpfEasing
{
    /// <summary>Matches <c>QuadraticEase</c> with <c>EasingMode.EaseOut</c>.</summary>
    public static double QuadraticOut(double t) => 1 - (1 - t) * (1 - t);

    /// <summary>Matches <c>CubicEase</c> with <c>EasingMode.EaseOut</c>.</summary>
    public static double CubicOut(double t) => 1 - (1 - t) * (1 - t) * (1 - t);

    /// <summary>
    /// Matches <c>BackEase</c> with <c>EasingMode.EaseOut</c>. WPF uses
    /// <c>t³ - a·t·sin(t·π)</c> for its ease-in curve rather than the Penner polynomial.
    /// </summary>
    public static double BackOut(double t, double amplitude)
    {
        var x = 1 - t;
        return 1 - (x * x * x - amplitude * x * Math.Sin(x * Math.PI));
    }
}
