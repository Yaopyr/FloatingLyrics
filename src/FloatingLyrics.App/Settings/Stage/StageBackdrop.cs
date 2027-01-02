namespace FloatingLyrics.App.Settings.Stage;

/// <summary>
/// Built-in synthetic backdrop for the settings stage material preview
/// (ADR-0014, ticket #44). The stage never samples the real desktop: this
/// animated, colourful pattern stands in for the wallpaper behind the glass so
/// blur, tint, luminosity and the clear-coat highlight can be judged on the
/// settings page.
/// <para>
/// The pattern is a bilinear four-corner gradient whose colours drift slowly,
/// three coloured blobs moving on slow Lissajous paths and a hard checker
/// pattern on top of everything (the checker gives the blur a visible
/// high-frequency texture to remove). It is pure arithmetic: no allocation and
/// no trigonometry per pixel — only <see cref="Create"/> evaluates a handful of
/// sin/cos per frame. All positions are in the virtual 1280x720 stage pixels.
/// </para>
/// </summary>
internal static class StageBackdrop
{
    /// <summary>Checker cell edge in virtual stage pixels.</summary>
    internal const int CheckerCellPixels = 24;

    // Light cells are lifted toward white, dark cells scaled down, so the
    // checker keeps a strong contrast over every gradient colour and blob.
    private const double LightCellLift = 0.35;
    private const double DarkCellScale = 0.45;

    private const double Blob0Radius = 230;
    private const double Blob1Radius = 200;
    private const double Blob2Radius = 180;

    internal readonly record struct Rgb(double R, double G, double B);

    internal readonly record struct Blob(double X, double Y, double Radius, Rgb Color, double Strength);

    /// <summary>Immutable animation state of one frame (render time → colours and blobs).</summary>
    internal sealed class Frame
    {
        public required Rgb TopLeft { get; init; }

        public required Rgb TopRight { get; init; }

        public required Rgb BottomLeft { get; init; }

        public required Rgb BottomRight { get; init; }

        public required Blob[] Blobs { get; init; }
    }

    /// <summary>
    /// Derives the frame state from the render time in seconds. Every colour
    /// and position is a slow sinusoid with its own phase and period (tens of
    /// seconds), so the backdrop visibly moves but never jumps.
    /// </summary>
    internal static Frame Create(double seconds)
    {
        var t = seconds;
        return new Frame
        {
            TopLeft = new Rgb(
                0.18 + 0.10 * Math.Sin(t * 0.31),
                0.30 + 0.12 * Math.Sin(t * 0.23 + 2.1),
                0.80 + 0.10 * Math.Sin(t * 0.19 + 4.2)),
            TopRight = new Rgb(
                0.78 + 0.12 * Math.Sin(t * 0.17 + 1.2),
                0.24 + 0.12 * Math.Sin(t * 0.29 + 0.4),
                0.50 + 0.16 * Math.Sin(t * 0.21 + 3.3)),
            BottomLeft = new Rgb(
                0.14 + 0.10 * Math.Sin(t * 0.25 + 2.6),
                0.66 + 0.12 * Math.Sin(t * 0.33 + 0.9),
                0.44 + 0.12 * Math.Sin(t * 0.27 + 5.0)),
            BottomRight = new Rgb(
                0.86 + 0.10 * Math.Sin(t * 0.21 + 3.9),
                0.56 + 0.14 * Math.Sin(t * 0.19 + 2.2),
                0.20 + 0.12 * Math.Sin(t * 0.31 + 1.1)),
            Blobs =
            [
                new Blob(
                    640 + 430 * Math.Sin(t * 0.21 + 0.4),
                    360 + 190 * Math.Cos(t * 0.17 + 1.3),
                    Blob0Radius,
                    new Rgb(0.95, 0.35, 0.55),
                    0.55),
                new Blob(
                    640 + 480 * Math.Cos(t * 0.13 + 2.0),
                    360 + 200 * Math.Sin(t * 0.19 + 0.7),
                    Blob1Radius,
                    new Rgb(0.25, 0.85, 0.95),
                    0.50),
                new Blob(
                    640 + 360 * Math.Sin(t * 0.16 + 4.1),
                    360 + 210 * Math.Cos(t * 0.23 + 2.9),
                    Blob2Radius,
                    new Rgb(0.98, 0.82, 0.25),
                    0.45),
            ],
        };
    }

    /// <summary>
    /// Evaluates the backdrop at one stage pixel coordinate; returns straight
    /// (non-premultiplied) colour channels in 0–1. Deterministic: the same
    /// frame and coordinate always yield the same colour.
    /// </summary>
    internal static void Evaluate(in Frame frame, double x, double y, out double r, out double g, out double b)
    {
        var u = x / (StageRenderer.VirtualWidth - 1);
        var v = y / (StageRenderer.VirtualHeight - 1);

        // Bilinear four-corner gradient.
        var topLeft = frame.TopLeft;
        var topRight = frame.TopRight;
        var bottomLeft = frame.BottomLeft;
        var bottomRight = frame.BottomRight;
        var topR = topLeft.R + (topRight.R - topLeft.R) * u;
        var topG = topLeft.G + (topRight.G - topLeft.G) * u;
        var topB = topLeft.B + (topRight.B - topLeft.B) * u;
        var bottomR = bottomLeft.R + (bottomRight.R - bottomLeft.R) * u;
        var bottomG = bottomLeft.G + (bottomRight.G - bottomLeft.G) * u;
        var bottomB = bottomLeft.B + (bottomRight.B - bottomLeft.B) * u;
        r = topR + (bottomR - topR) * v;
        g = topG + (bottomG - topG) * v;
        b = topB + (bottomB - topB) * v;

        // Additive coloured blobs, smooth quadratic falloff, no square roots.
        var blobs = frame.Blobs;
        for (var i = 0; i < blobs.Length; i++)
        {
            var blob = blobs[i];
            var dx = x - blob.X;
            var dy = y - blob.Y;
            var distanceSquared = dx * dx + dy * dy;
            var radiusSquared = blob.Radius * blob.Radius;
            if (distanceSquared >= radiusSquared)
            {
                continue;
            }

            var weight = 1 - distanceSquared / radiusSquared;
            weight *= weight * blob.Strength;
            r += blob.Color.R * weight;
            g += blob.Color.G * weight;
            b += blob.Color.B * weight;
        }

        r = Math.Clamp(r, 0, 1);
        g = Math.Clamp(g, 0, 1);
        b = Math.Clamp(b, 0, 1);

        // Checker pattern on top: light cells lift toward white, dark cells
        // darken. Integer cell coordinates keep the edges hard.
        var cell = (((int)x / CheckerCellPixels) + ((int)y / CheckerCellPixels)) & 1;
        if (cell == 0)
        {
            r += (1 - r) * LightCellLift;
            g += (1 - g) * LightCellLift;
            b += (1 - b) * LightCellLift;
        }
        else
        {
            r *= DarkCellScale;
            g *= DarkCellScale;
            b *= DarkCellScale;
        }
    }
}
