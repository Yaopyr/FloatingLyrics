namespace FloatingLyrics.Core.Placement;

public static class PlacementEngine
{
    private const int FallbackCandidates = 20;

    public static PixelRect Place(
        double width,
        double height,
        IReadOnlyList<PixelRect> workAreas,
        IReadOnlyList<PixelRect> occupied,
        PlacementOptions options,
        Random random)
    {
        ArgumentNullException.ThrowIfNull(workAreas);
        ArgumentNullException.ThrowIfNull(occupied);
        ArgumentNullException.ThrowIfNull(options);
        ArgumentNullException.ThrowIfNull(random);

        if (workAreas.Count == 0)
        {
            throw new ArgumentException("At least one work area is required.", nameof(workAreas));
        }

        for (var i = 0; i < options.Attempts; i++)
        {
            var candidate = CreateCandidate(RandomArea(workAreas, random), width, height, options.Margin, random);
            if (OverlapArea(candidate, occupied, options.Gap) <= 0)
            {
                return candidate;
            }
        }

        var best = default(PixelRect);
        var bestOverlap = double.PositiveInfinity;
        for (var i = 0; i < FallbackCandidates; i++)
        {
            var candidate = CreateCandidate(RandomArea(workAreas, random), width, height, options.Margin, random);
            var overlap = OverlapArea(candidate, occupied, options.Gap);
            if (overlap < bestOverlap)
            {
                bestOverlap = overlap;
                best = candidate;
            }
        }

        return best;
    }

    private static PixelRect RandomArea(IReadOnlyList<PixelRect> workAreas, Random random) =>
        workAreas[random.Next(workAreas.Count)];

    private static PixelRect CreateCandidate(PixelRect area, double width, double height, double margin, Random random)
    {
        var effectiveMargin = area.Width - 2 * margin <= 0 || area.Height - 2 * margin <= 0
            ? 0
            : Math.Max(0, margin);

        var usableWidth = Math.Max(0, area.Width - 2 * effectiveMargin);
        var usableHeight = Math.Max(0, area.Height - 2 * effectiveMargin);
        var candidateWidth = Math.Clamp(width, 0, usableWidth);
        var candidateHeight = Math.Clamp(height, 0, usableHeight);

        var minX = area.X + effectiveMargin;
        var minY = area.Y + effectiveMargin;
        var maxX = area.Right - effectiveMargin - candidateWidth;
        var maxY = area.Bottom - effectiveMargin - candidateHeight;

        var x = Sample(minX, maxX, random);
        var y = Sample(minY, maxY, random);

        return new PixelRect(x, y, candidateWidth, candidateHeight);
    }

    private static double Sample(double min, double max, Random random) =>
        max <= min ? min : min + random.NextDouble() * (max - min);

    private static double OverlapArea(PixelRect candidate, IReadOnlyList<PixelRect> occupied, double gap)
    {
        var total = 0.0;
        foreach (var rect in occupied)
        {
            total += candidate.IntersectionArea(rect.Inflate(gap));
        }

        return total;
    }
}
