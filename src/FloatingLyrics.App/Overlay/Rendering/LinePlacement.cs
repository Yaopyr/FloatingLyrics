using FloatingLyrics.Core.Config;
using FloatingLyrics.Core.Placement;

namespace FloatingLyrics.App.Overlay.Rendering;

/// <summary>
/// Shared placement math for one lyric line. The surface is placed inside the
/// monitor work area, avoiding the already occupied anchors when the caller
/// provides them; the caller decides whether overlap avoidance applies.
/// </summary>
internal static class LinePlacement
{
    /// <summary>
    /// Places the padded surface for <paramref name="plan"/> inside
    /// <paramref name="workArea"/> and returns the physical-pixel anchor.
    /// </summary>
    internal static PixelRect Place(
        LineLayoutPlan plan,
        double dpiScale,
        AppConfig config,
        PixelRect workArea,
        IReadOnlyList<PixelRect> occupied,
        Random random)
    {
        var width = (plan.ContentSize.Width + LinePreparation.WindowPadding * 2) * dpiScale;
        var height = (plan.ContentSize.Height + LinePreparation.WindowPadding * 2) * dpiScale;
        var margin = Math.Max(0, config.Layout.Margin) * dpiScale;
        var gap = Math.Max(0, config.Layout.Gap) * dpiScale;

        return PlacementEngine.Place(
            width,
            height,
            new[] { workArea },
            occupied,
            new PlacementOptions(margin, gap),
            random);
    }
}
