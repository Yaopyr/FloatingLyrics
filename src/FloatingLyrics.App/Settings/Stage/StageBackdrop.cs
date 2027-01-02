namespace FloatingLyrics.App.Settings.Stage;

/// <summary>
/// Built-in synthetic "demo wallpaper" for the settings stage material preview
/// (ADR-0014, ticket #44). The stage never samples the real desktop: this
/// animated, colourful backdrop stands in for the wallpaper behind the glass so
/// blur, tint, luminosity and the clear-coat highlight can be judged on the
/// settings page.
/// <para>
/// The wallpaper reads as an abstract aurora: a bilinear four-corner gradient
/// in saturated violet, rose, teal and amber whose colours drift slowly; three
/// large soft colour glows drifting on slow Lissajous paths; two broad
/// luminous silk ribbons sweeping across the stage; a handful of soft bokeh
/// orbs; and a sparse field of tiny twinkling light sparkles. The glows, orbs
/// and sparkles give the glass a gentle local texture to smooth out, but there
/// is no tile or checker pattern and no hard edge anywhere, and no channel
/// ever drops below <see cref="MinimumChannel"/>, so no region can read as a
/// dark block. It is pure arithmetic: no allocation and no trigonometry per
/// pixel — only <see cref="Create"/> evaluates a handful of sin/cos per frame.
/// All positions are in the virtual 1280x720 stage pixels.
/// </para>
/// </summary>
internal static class StageBackdrop
{
    /// <summary>
    /// Lower bound of every output channel: the wallpaper stays colourful and
    /// well away from black everywhere, so it can never show a near-black patch.
    /// </summary>
    internal const double MinimumChannel = 0.14;

    // Sparkle field: at most one candidate glint per square cell of the stage,
    // positioned by a hash of the cell so the field looks scattered rather
    // than gridded. Empty cells store zero radius and cost one comparison.
    private const int SparkleCell = 64;
    private const int SparkleCellShift = 6;
    private const int SparkleColumns = StageRenderer.VirtualWidth / SparkleCell;
    private const int SparkleRows = (StageRenderer.VirtualHeight + SparkleCell - 1) / SparkleCell;
    private const double SparkleDensity = 0.50;
    private const double SparkleMinRadius = 4.0;
    private const double SparkleMaxRadius = 8.5;

    private const double InvVirtualWidth = 1.0 / (StageRenderer.VirtualWidth - 1);
    private const double InvVirtualHeight = 1.0 / (StageRenderer.VirtualHeight - 1);

    private const double Blob0Radius = 235;
    private const double Blob1Radius = 205;
    private const double Blob2Radius = 185;

    internal readonly record struct Rgb(double R, double G, double B);

    /// <summary>
    /// Soft additive light: a large colour glow, a bokeh orb or one sparkle
    /// (zero squared radius marks an empty sparkle cell). The quadratic
    /// falloff is evaluated as <c>(RadiusSquared − d²)² × WeightScale</c>,
    /// which equals the light's strength at its centre and needs no division:
    /// <see cref="WeightScale"/> is the strength pre-divided by the squared
    /// radius squared.
    /// </summary>
    internal readonly record struct Glow(double X, double Y, double RadiusSquared, double WeightScale, Rgb Tint);

    /// <summary>
    /// A broad luminous silk ribbon curving across the stage. Its centre line
    /// is <c>CenterY + Slope·dx + Bend·(dx/640)²</c> with dx = x − 640; the
    /// band weight is <c>(1 − d²)²</c> with d normalised by the half-width
    /// (stored inverted), and <see cref="Tint"/> already carries the strength.
    /// </summary>
    internal readonly record struct Ribbon(
        double CenterY,
        double Slope,
        double Bend,
        double InvHalfWidth,
        Rgb Tint);

    /// <summary>Immutable animation state of one frame (render time → colours and light positions).</summary>
    internal sealed class Frame
    {
        public required Rgb TopLeft { get; init; }

        public required Rgb TopRight { get; init; }

        public required Rgb BottomLeft { get; init; }

        public required Rgb BottomRight { get; init; }

        /// <summary>Three large colour glows followed by the six bokeh orbs.</summary>
        public required Glow[] Glows { get; init; }

        public required Ribbon[] Ribbons { get; init; }

        /// <summary>Row-major sparkle cells (<see cref="SparkleColumns"/> × <see cref="SparkleRows"/>).</summary>
        public required Glow[] Sparkles { get; init; }
    }

    /// <summary>
    /// Derives the frame state from the render time in seconds. Every colour
    /// and position is a slow sinusoid with its own phase and period (tens of
    /// seconds), so the wallpaper visibly moves but never jumps. The seat of
    /// each glow, orb, ribbon and sparkle is fixed here; <see cref="Evaluate"/>
    /// only does arithmetic.
    /// </summary>
    internal static Frame Create(double seconds)
    {
        var t = seconds;

        // Saturated four-corner aurora: violet, rose, teal, amber. All four
        // corners stay mid-bright (no dark corner), so the gradient never dips
        // toward black.
        var topLeft = new Rgb(
            0.17 + (0.06 * Math.Sin(t * 0.29)),
            0.21 + (0.06 * Math.Sin(t * 0.23 + 2.1)),
            0.72 + (0.05 * Math.Sin(t * 0.19 + 4.2)));
        var topRight = new Rgb(
            0.72 + (0.05 * Math.Sin(t * 0.17 + 1.2)),
            0.24 + (0.08 * Math.Sin(t * 0.27 + 0.4)),
            0.52 + (0.07 * Math.Sin(t * 0.21 + 3.3)));
        var bottomLeft = new Rgb(
            0.09 + (0.04 * Math.Sin(t * 0.25 + 2.6)),
            0.48 + (0.07 * Math.Sin(t * 0.31 + 0.9)),
            0.65 + (0.06 * Math.Sin(t * 0.23 + 5.0)));
        var bottomRight = new Rgb(
            0.84 + (0.04 * Math.Sin(t * 0.21 + 3.9)),
            0.46 + (0.07 * Math.Sin(t * 0.19 + 2.2)),
            0.22 + (0.06 * Math.Sin(t * 0.33 + 1.1)));

        // Three large colour glows: rose, aqua and gold, on slow Lissajous
        // paths through the middle of the stage.
        var glows = new Glow[9];
        glows[0] = GlowAt(
            640 + (430 * Math.Sin(t * 0.21 + 0.4)),
            360 + (190 * Math.Cos(t * 0.17 + 1.3)),
            Blob0Radius,
            new Rgb(0.98, 0.42, 0.62),
            0.38);
        glows[1] = GlowAt(
            640 + (470 * Math.Cos(t * 0.13 + 2.0)),
            360 + (200 * Math.Sin(t * 0.19 + 0.7)),
            Blob1Radius,
            new Rgb(0.30, 0.86, 0.96),
            0.34);
        glows[2] = GlowAt(
            640 + (360 * Math.Sin(t * 0.16 + 4.1)),
            360 + (210 * Math.Cos(t * 0.23 + 2.9)),
            Blob2Radius,
            new Rgb(1.00, 0.82, 0.34),
            0.28);

        // Six soft bokeh orbs in pale warm/cool tints, each drifting a little
        // around its home position.
        glows[3] = Orb(t, 176, 148, 70, 44, 0.14, 0.3, 62, new Rgb(1.00, 0.94, 0.86), 0.42);
        glows[4] = Orb(t, 392, 566, 84, 40, 0.11, 2.2, 48, new Rgb(1.00, 0.76, 0.84), 0.34);
        glows[5] = Orb(t, 786, 126, 90, 46, 0.13, 4.0, 74, new Rgb(0.78, 0.92, 1.00), 0.40);
        glows[6] = Orb(t, 1034, 258, 66, 52, 0.16, 1.4, 44, new Rgb(1.00, 0.92, 0.62), 0.34);
        glows[7] = Orb(t, 918, 598, 80, 38, 0.12, 5.1, 56, new Rgb(0.86, 0.78, 1.00), 0.36);
        glows[8] = Orb(t, 1188, 468, 54, 60, 0.15, 3.3, 40, new Rgb(0.74, 1.00, 0.86), 0.32);

        // Two silk ribbons: a wide lavender-white one sweeping the lower half
        // and a narrower sky-blue one arcing over the upper-left, both drifting
        // slowly in height, tilt and curvature.
        var ribbons = new Ribbon[]
        {
            new(
                CenterY: 560 + (90 * Math.Sin(t * 0.11 + 2.45)),
                Slope: 0.20 + (0.10 * Math.Sin(t * 0.07 + 2.4)),
                Bend: 120 + (60 * Math.Cos(t * 0.09 + 1.1)),
                InvHalfWidth: 1.0 / 105,
                Tint: Scale(new Rgb(0.95, 0.88, 1.00), 0.22)),
            new(
                CenterY: 120 + (70 * Math.Cos(t * 0.13 + 0.86)),
                Slope: -0.24 + (0.08 * Math.Sin(t * 0.08 + 4.6)),
                Bend: -120 + (60 * Math.Sin(t * 0.10 + 0.3)),
                InvHalfWidth: 1.0 / 85,
                Tint: Scale(new Rgb(0.60, 0.92, 1.00), 0.18)),
        };

        // Sparse twinkling sparkles: warm white, pale gold or pale cyan dust.
        var sparkles = new Glow[SparkleColumns * SparkleRows];
        for (var cellY = 0; cellY < SparkleRows; cellY++)
        {
            for (var cellX = 0; cellX < SparkleColumns; cellX++)
            {
                var index = (cellY * SparkleColumns) + cellX;
                if (Hash(cellX, cellY, 0x9E37) >= SparkleDensity)
                {
                    sparkles[index] = default;
                    continue;
                }

                var radius = SparkleMinRadius + ((SparkleMaxRadius - SparkleMinRadius) * Hash(cellX, cellY, 0x51ED));
                var margin = radius + 2;
                var x = (cellX * SparkleCell) + margin + ((SparkleCell - (2 * margin)) * Hash(cellX, cellY, 0x1B87));
                var y = (cellY * SparkleCell) + margin + ((SparkleCell - (2 * margin)) * Hash(cellX, cellY, 0x2F9D));
                var twinkle = 0.72 + (0.28 * Math.Sin(
                    (t * (0.55 + (0.5 * Hash(cellX, cellY, 0x77C1)))) + (6.283 * Hash(cellX, cellY, 0x3A5F))));
                var strength = (0.24 + (0.30 * Hash(cellX, cellY, 0x6D2B))) * twinkle;
                var tint = Hash(cellX, cellY, 0x4C1F);
                var color = tint < 0.45
                    ? new Rgb(1.00, 0.97, 0.90)
                    : tint < 0.8
                        ? new Rgb(1.00, 0.90, 0.70)
                        : new Rgb(0.82, 0.96, 1.00);
                sparkles[index] = GlowAt(x, y, radius, color, strength);
            }
        }

        return new Frame
        {
            TopLeft = topLeft,
            TopRight = topRight,
            BottomLeft = bottomLeft,
            BottomRight = bottomRight,
            Glows = glows,
            Ribbons = ribbons,
            Sparkles = sparkles,
        };
    }

    /// <summary>
    /// Evaluates the wallpaper at one stage pixel coordinate; returns straight
    /// (non-premultiplied) colour channels in 0–1. Deterministic: the same
    /// frame and coordinate always yield the same colour.
    /// </summary>
    internal static void Evaluate(in Frame frame, double x, double y, out double r, out double g, out double b)
    {
        // Reciprocal multiplies instead of two divisions: this runs for both
        // resolution passes of every composed frame (about 288k pixels).
        var u = x * InvVirtualWidth;
        var v = y * InvVirtualHeight;

        // 1. Bilinear four-corner gradient.
        var topLeft = frame.TopLeft;
        var topRight = frame.TopRight;
        var bottomLeft = frame.BottomLeft;
        var bottomRight = frame.BottomRight;
        var topR = topLeft.R + ((topRight.R - topLeft.R) * u);
        var topG = topLeft.G + ((topRight.G - topLeft.G) * u);
        var topB = topLeft.B + ((topRight.B - topLeft.B) * u);
        var bottomR = bottomLeft.R + ((bottomRight.R - bottomLeft.R) * u);
        var bottomG = bottomLeft.G + ((bottomRight.G - bottomLeft.G) * u);
        var bottomB = bottomLeft.B + ((bottomRight.B - bottomLeft.B) * u);
        r = topR + ((bottomR - topR) * v);
        g = topG + ((bottomG - topG) * v);
        b = topB + ((bottomB - topB) * v);

        // 2. Additive colour glows and bokeh orbs: smooth quadratic falloff,
        // no square roots and no division.
        var glows = frame.Glows;
        for (var i = 0; i < glows.Length; i++)
        {
            ref readonly var glow = ref glows[i];
            var dx = x - glow.X;
            var dy = y - glow.Y;
            var remaining = glow.RadiusSquared - ((dx * dx) + (dy * dy));
            if (remaining <= 0)
            {
                continue;
            }

            var weight = remaining * remaining * glow.WeightScale;
            r += glow.Tint.R * weight;
            g += glow.Tint.G * weight;
            b += glow.Tint.B * weight;
        }

        // 3. Silk ribbons: soft luminous bands along a slowly curving centre
        // line, quadratic falloff across the band.
        var across = x - (StageRenderer.VirtualWidth * 0.5);
        var acrossSquared = across * across * (1.0 / (640.0 * 640.0));
        var ribbons = frame.Ribbons;
        for (var i = 0; i < ribbons.Length; i++)
        {
            ref readonly var ribbon = ref ribbons[i];
            var center = ribbon.CenterY + (ribbon.Slope * across) + (ribbon.Bend * acrossSquared);
            var d = (y - center) * ribbon.InvHalfWidth;
            if (d <= -1 || d >= 1)
            {
                continue;
            }

            var weight = 1 - (d * d);
            weight *= weight;
            r += ribbon.Tint.R * weight;
            g += ribbon.Tint.G * weight;
            b += ribbon.Tint.B * weight;
        }

        // 4. At most one sparkle per cell: a tiny soft glint.
        var cellX = (int)x >> SparkleCellShift;
        var cellY = (int)y >> SparkleCellShift;
        if ((uint)cellX < SparkleColumns && (uint)cellY < SparkleRows)
        {
            ref readonly var sparkle = ref frame.Sparkles[(cellY * SparkleColumns) + cellX];
            var dx = x - sparkle.X;
            var dy = y - sparkle.Y;
            var remaining = sparkle.RadiusSquared - ((dx * dx) + (dy * dy));
            if (remaining > 0)
            {
                var weight = remaining * remaining * sparkle.WeightScale;
                r += sparkle.Tint.R * weight;
                g += sparkle.Tint.G * weight;
                b += sparkle.Tint.B * weight;
            }
        }

        // 5. Clamp to [MinimumChannel, 1]: bright ceiling, and a floor that
        // keeps every region well away from black.
        r = Math.Clamp(r, MinimumChannel, 1);
        g = Math.Clamp(g, MinimumChannel, 1);
        b = Math.Clamp(b, MinimumChannel, 1);
    }

    /// <summary>Packs one soft light for <see cref="Evaluate"/> (strength folded into the weight scale).</summary>
    private static Glow GlowAt(double x, double y, double radius, Rgb color, double strength)
    {
        var radiusSquared = radius * radius;
        return new Glow(x, y, radiusSquared, strength / (radiusSquared * radiusSquared), color);
    }

    /// <summary>A bokeh orb drifting a little around its home position.</summary>
    private static Glow Orb(
        double t,
        double x,
        double y,
        double amplitudeX,
        double amplitudeY,
        double speed,
        double phase,
        double radius,
        Rgb color,
        double strength) =>
        GlowAt(
            x + (amplitudeX * Math.Sin((t * speed) + phase)),
            y + (amplitudeY * Math.Cos((t * speed * 0.83) + (phase * 1.7))),
            radius,
            color,
            strength);

    private static Rgb Scale(Rgb color, double factor) => new(color.R * factor, color.G * factor, color.B * factor);

    /// <summary>
    /// Deterministic cell hash in [0, 1): integer mixing of the cell index and
    /// a salt, so every sparkle attribute comes from pure arithmetic.
    /// </summary>
    private static double Hash(int x, int y, int salt)
    {
        var h = unchecked((uint)((x * 374761393) + (y * 668265263) + (salt * 1274126177)));
        h = unchecked((h ^ (h >> 13)) * 1274126177u);
        h ^= h >> 16;
        return (h & 0xFFFFFF) / 16777216.0;
    }
}
