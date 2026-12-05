namespace FloatingLyrics.App.Overlay.Rendering;

/// <summary>
/// One particle dissolve of a rendered lyric frame. The particle split, motion,
/// alpha falloff, stagger and lifetime are a direct port of the former WPF
/// dust exit; only the snapshot source changed (the
/// software compositor's finished frame instead of a WPF render target).
/// </summary>
public sealed class DustExit : IDisposable
{
    /// <summary>Hard cap of the dust loop, matching the old 2.1 s limit.</summary>
    public const double MaxSeconds = 2.1;

    private const double SmallestBlock = 2;
    private const double ParticleBudget = 12000;

    private readonly byte[] _snapshot;
    private readonly int _snapshotWidth;
    private readonly int _snapshotHeight;
    private readonly double _dpr;
    private readonly DustParticle[] _particles;
    private readonly DustSourceRect[] _sourceRects;
    private readonly double _lifetimeSeconds;
    private bool _disposed;

    private DustExit(
        byte[] snapshot,
        int snapshotWidth,
        int snapshotHeight,
        double dpr,
        int offsetX,
        int offsetY,
        int pixelWidth,
        int pixelHeight,
        DustParticle[] particles,
        DustSourceRect[] sourceRects,
        double lifetimeSeconds)
    {
        _snapshot = snapshot;
        _snapshotWidth = snapshotWidth;
        _snapshotHeight = snapshotHeight;
        _dpr = dpr;
        OffsetX = offsetX;
        OffsetY = offsetY;
        PixelWidth = pixelWidth;
        PixelHeight = pixelHeight;
        _particles = particles;
        _sourceRects = sourceRects;
        _lifetimeSeconds = lifetimeSeconds;
    }

    /// <summary>
    /// Width of the buffer <see cref="Render"/> fills: the ink bounding box plus
    /// the crop padding on both sides, not the whole line window.
    /// </summary>
    public int PixelWidth { get; }

    /// <summary>Height of the buffer <see cref="Render"/> fills.</summary>
    public int PixelHeight { get; }

    /// <summary>
    /// Left edge of the dust buffer relative to the line surface (the full
    /// frame, before the ink crop). Negative when the crop reaches past the
    /// frame's left edge.
    /// </summary>
    public int OffsetX { get; }

    /// <summary>
    /// Top edge of the dust buffer relative to the line surface (the full
    /// frame, before the ink crop).
    /// </summary>
    public int OffsetY { get; }

    public int ParticleCount => _particles.Length;

    /// <summary>Width of the cropped ink-bounds snapshot; exposed for tests.</summary>
    internal int SnapshotPixelWidth => _snapshotWidth;

    /// <summary>Height of the cropped ink-bounds snapshot; exposed for tests.</summary>
    internal int SnapshotPixelHeight => _snapshotHeight;

    /// <summary>Source blocks inside the snapshot; exposed so tests can verify bounds.</summary>
    public IReadOnlyList<DustSourceRect> SourceRects => _sourceRects;

    /// <summary>Glyph a particle follows in per-character mode; 0 otherwise.</summary>
    public int GetParticleGlyphIndex(int index) => _particles[index].GlyphIndex;

    /// <summary>Total seconds after which the dissolve is over.</summary>
    public double LifetimeSeconds => _lifetimeSeconds;

    /// <summary>
    /// Splits <paramref name="frame"/> (top-down premultiplied BGRA32) into
    /// particle blocks. Only the ink bounding box is copied into the snapshot;
    /// particle positions stay in frame coordinates until that copy is made.
    /// <paramref name="glyphWidths"/> is optional; when given, particles are
    /// mapped to the glyph whose horizontal span they fall in, reproducing the
    /// per-character float/shake follow of the old dust exit.
    /// <paramref name="paddingPixels"/> is the crop padding around the ink
    /// bounding box, chosen by the caller to preserve the old travel room.
    /// </summary>
    public static DustExit Create(
        ReadOnlySpan<byte> frame,
        int width,
        int height,
        double dpr,
        int paddingPixels,
        int seed,
        IReadOnlyList<double>? glyphWidths = null)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(width, 1);
        ArgumentOutOfRangeException.ThrowIfLessThan(height, 1);
        ArgumentOutOfRangeException.ThrowIfLessThan(paddingPixels, 0);

        var length = width * height * 4;
        if (frame.Length < length)
        {
            throw new ArgumentException("The frame is smaller than its pixel size.", nameof(frame));
        }

        var random = new Random(seed);
        var block = Math.Max(
            (int)SmallestBlock,
            (int)Math.Ceiling(Math.Sqrt((double)width * height / ParticleBudget)));
        var particles = new List<DustParticle>(4096);
        var maxEnd = 0.0;
        var inkMinX = int.MaxValue;
        var inkMaxX = int.MinValue;
        var inkMinY = int.MaxValue;
        var inkMaxY = int.MinValue;

        for (var y = 0; y < height; y += block)
        {
            var blockHeight = Math.Min(block, height - y);
            for (var x = 0; x < width; x += block)
            {
                var blockWidth = Math.Min(block, width - x);
                if (!HasVisiblePixels(frame, width, x, y, blockWidth, blockHeight))
                {
                    continue;
                }

                inkMinX = Math.Min(inkMinX, x);
                inkMaxX = Math.Max(inkMaxX, x + blockWidth);
                inkMinY = Math.Min(inkMinY, y);
                inkMaxY = Math.Max(inkMaxY, y + blockHeight);
                var delay = 0.52 * (x / (double)width) + random.NextDouble() * 0.18;
                var life = 1.1 + random.NextDouble() * 0.3;
                particles.Add(new DustParticle
                {
                    SourceX = x,
                    SourceY = y,
                    SourceWidth = blockWidth,
                    SourceHeight = blockHeight,
                    VelocityX = 12 + random.NextDouble() * 26,
                    VelocityY = -12 + random.NextDouble() * 20,
                    AccelerationX = 35 + random.NextDouble() * 50,
                    AccelerationY = -38 + random.NextDouble() * 26,
                    Phase = random.NextDouble() * Math.Tau,
                    Delay = delay,
                    Life = life,
                });
                maxEnd = Math.Max(maxEnd, delay + life);
            }
        }

        // With no ink, keep the whole frame so the empty-frame behavior and
        // buffer size stay the same.
        if (inkMaxX <= inkMinX || inkMaxY <= inkMinY)
        {
            inkMinX = 0;
            inkMinY = 0;
            inkMaxX = width;
            inkMaxY = height;
        }

        // Glyph mapping runs on the original frame-coordinate ink bounds,
        // before the particles are remapped into the snapshot below.
        if (glyphWidths is { Count: > 0 } && particles.Count > 0 && inkMaxX > inkMinX)
        {
            AssignParticleGlyphs(particles, inkMinX, inkMaxX, glyphWidths);
        }

        // The snapshot holds only the ink bounding box; pixels outside it are
        // transparent and no particle ever samples them.
        var snapshotWidth = inkMaxX - inkMinX;
        var snapshotHeight = inkMaxY - inkMinY;
        var snapshot = new byte[snapshotWidth * snapshotHeight * 4];
        for (var row = 0; row < snapshotHeight; row++)
        {
            frame.Slice(((inkMinY + row) * width + inkMinX) * 4, snapshotWidth * 4)
                .CopyTo(snapshot.AsSpan(row * snapshotWidth * 4));
        }

        foreach (var particle in particles)
        {
            particle.SourceX -= inkMinX;
            particle.SourceY -= inkMinY;
        }

        // The crop is computed inside the snapshot; adding the snapshot origin
        // back keeps the public offsets relative to the line surface.
        var (cropX, cropY, cropWidth, cropHeight) = ComputeCrop(
            snapshotWidth,
            snapshotHeight,
            0,
            snapshotWidth,
            0,
            snapshotHeight,
            paddingPixels);

        foreach (var particle in particles)
        {
            particle.X = particle.SourceX - cropX;
            particle.Y = particle.SourceY - cropY;
        }

        var particleArray = particles.ToArray();
        var sourceRects = new DustSourceRect[particleArray.Length];
        for (var i = 0; i < particleArray.Length; i++)
        {
            var particle = particleArray[i];
            sourceRects[i] = new DustSourceRect(
                particle.SourceX,
                particle.SourceY,
                particle.SourceWidth,
                particle.SourceHeight);
        }

        return new DustExit(
            snapshot,
            snapshotWidth,
            snapshotHeight,
            dpr,
            inkMinX + cropX,
            inkMinY + cropY,
            cropWidth,
            cropHeight,
            particleArray,
            sourceRects,
            Math.Min(MaxSeconds, maxEnd));
    }

    private static (int X, int Y, int Width, int Height) ComputeCrop(
        int width,
        int height,
        int inkMinX,
        int inkMaxX,
        int inkMinY,
        int inkMaxY,
        int paddingPixels)
    {
        if (inkMaxX <= inkMinX || inkMaxY <= inkMinY)
        {
            // Defensive: Create normalizes empty ink bounds to the full frame,
            // so this branch is unreachable today.
            return (-paddingPixels, -paddingPixels, width + paddingPixels * 2, height + paddingPixels * 2);
        }

        return (
            inkMinX - paddingPixels,
            inkMinY - paddingPixels,
            inkMaxX - inkMinX + paddingPixels * 2,
            inkMaxY - inkMinY + paddingPixels * 2);
    }

    /// <summary>
    /// Renders the dissolve at <paramref name="elapsedSeconds"/> into
    /// <paramref name="target"/>. The buffer is fully cleared first, so an
    /// elapsed time past every particle's life leaves it transparent.
    /// </summary>
    public void Render(double elapsedSeconds, Span<byte> target, int targetWidth, int targetHeight)
    {
        Render(elapsedSeconds, target, targetWidth, targetHeight, null, null);
    }

    /// <summary>
    /// Renders the dissolve and adds an optional per-glyph live-motion shift
    /// (already in device pixels). Particles without a glyph mapping use
    /// index 0, which lets a whole-line shift use a single entry. The target is
    /// normally the dust layered window's DIB span.
    /// </summary>
    public void Render(
        double elapsedSeconds,
        Span<byte> target,
        int targetWidth,
        int targetHeight,
        IReadOnlyList<double>? glyphShiftX,
        IReadOnlyList<double>? glyphShiftY)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(targetWidth, 1);
        ArgumentOutOfRangeException.ThrowIfLessThan(targetHeight, 1);
        var length = targetWidth * targetHeight * 4;
        if (target.Length < length)
        {
            throw new ArgumentException("The target is smaller than its pixel size.", nameof(target));
        }

        if (_disposed)
        {
            return;
        }

        target[..length].Clear();
        var shiftX = glyphShiftX is { Count: > 0 } ? glyphShiftX : null;
        var shiftY = glyphShiftY is { Count: > 0 } ? glyphShiftY : null;

        foreach (var particle in _particles)
        {
            var t = elapsedSeconds - particle.Delay;
            double scale = 1;
            double opacity = 1;
            double dx = 0;
            double dy = 0;
            if (t >= 0)
            {
                var life = t / particle.Life;
                if (life >= 1)
                {
                    continue;
                }

                var t2 = t * t;
                dx = (particle.VelocityX * t + particle.AccelerationX * t2) * _dpr;
                dy = (particle.VelocityY * t + particle.AccelerationY * t2
                    + Math.Sin(5 * t + particle.Phase) * 7 * t) * _dpr;
                scale = 1 - 0.65 * life;
                opacity = 1 - Math.Pow(life, 1.6);
            }

            var glyphIndex = particle.GlyphIndex;
            if (shiftX is not null
                && shiftY is not null
                && glyphIndex >= 0
                && glyphIndex < shiftX.Count
                && glyphIndex < shiftY.Count)
            {
                dx += shiftX[glyphIndex];
                dy += shiftY[glyphIndex];
            }

            var targetBlockWidth = Math.Max(1, (int)Math.Round(particle.SourceWidth * scale));
            var targetBlockHeight = Math.Max(1, (int)Math.Round(particle.SourceHeight * scale));
            var left = (int)Math.Round(
                particle.X + (particle.SourceWidth - targetBlockWidth) / 2.0 + dx);
            var top = (int)Math.Round(
                particle.Y + (particle.SourceHeight - targetBlockHeight) / 2.0 + dy);
            var x0 = Math.Max(0, left);
            var x1 = Math.Min(targetWidth, left + targetBlockWidth);
            var y0 = Math.Max(0, top);
            var y1 = Math.Min(targetHeight, top + targetBlockHeight);
            if (x0 >= x1 || y0 >= y1)
            {
                continue;
            }

            var factor = (int)(opacity * 255);
            if (factor <= 0)
            {
                continue;
            }

            for (var y = y0; y < y1; y++)
            {
                var sourceY = particle.SourceY + Math.Min(
                    particle.SourceHeight - 1,
                    (int)((y - top + 0.5) * particle.SourceHeight / targetBlockHeight));
                if (sourceY < 0 || sourceY >= _snapshotHeight)
                {
                    continue;
                }

                var row = sourceY * _snapshotWidth;
                var destinationRow = y * targetWidth;
                for (var x = x0; x < x1; x++)
                {
                    var sourceX = particle.SourceX + Math.Min(
                        particle.SourceWidth - 1,
                        (int)((x - left + 0.5) * particle.SourceWidth / targetBlockWidth));
                    if (sourceX < 0 || sourceX >= _snapshotWidth)
                    {
                        continue;
                    }

                    var source = (row + sourceX) * 4;
                    var alpha = _snapshot[source + 3] * factor / 255;
                    if (alpha <= 0)
                    {
                        continue;
                    }

                    var destination = (destinationRow + x) * 4;
                    var inverse = 255 - alpha;
                    target[destination] = (byte)(
                        _snapshot[source] * factor / 255 + target[destination] * inverse / 255);
                    target[destination + 1] = (byte)(
                        _snapshot[source + 1] * factor / 255 + target[destination + 1] * inverse / 255);
                    target[destination + 2] = (byte)(
                        _snapshot[source + 2] * factor / 255 + target[destination + 2] * inverse / 255);
                    target[destination + 3] = (byte)(
                        alpha + target[destination + 3] * inverse / 255);
                }
            }
        }
    }

    /// <summary>True once the dissolve's longest particle (capped at 2.1 s) is done.</summary>
    public bool Completed(double elapsedSeconds) => elapsedSeconds >= _lifetimeSeconds;

    public void Dispose() => _disposed = true;

    private static bool HasVisiblePixels(
        ReadOnlySpan<byte> pixels,
        int width,
        int x,
        int y,
        int blockWidth,
        int blockHeight)
    {
        for (var row = 0; row < blockHeight; row++)
        {
            var offset = ((y + row) * width + x) * 4;
            for (var column = 0; column < blockWidth; column++)
            {
                if (pixels[offset + column * 4 + 3] > 4)
                {
                    return true;
                }
            }
        }

        return false;
    }

    /// <summary>
    /// Distributes particles across the line's glyphs by their horizontal
    /// position, so per-character float/shake can be applied to each block.
    /// The mapping is proportional over the snapshot's ink range.
    /// </summary>
    private static void AssignParticleGlyphs(
        List<DustParticle> particles,
        int inkMinX,
        int inkMaxX,
        IReadOnlyList<double> glyphWidths)
    {
        var count = glyphWidths.Count;
        var cuts = new double[count];
        var total = 0.0;
        for (var i = 0; i < count; i++)
        {
            total += Math.Max(0.001, glyphWidths[i]);
            cuts[i] = total;
        }

        var span = inkMaxX - inkMinX;
        foreach (var particle in particles)
        {
            var fraction = Math.Clamp(
                (particle.SourceX + particle.SourceWidth / 2.0 - inkMinX) / span,
                0,
                1);
            var index = 0;
            while (index < count - 1 && fraction * total > cuts[index])
            {
                index++;
            }

            particle.GlyphIndex = index;
        }
    }

    private sealed class DustParticle
    {
        public int SourceX { get; set; }

        public int SourceY { get; set; }

        public int SourceWidth { get; init; }

        public int SourceHeight { get; init; }

        public double X { get; set; }

        public double Y { get; set; }

        public double VelocityX { get; init; }

        public double VelocityY { get; init; }

        public double AccelerationX { get; init; }

        public double AccelerationY { get; init; }

        public double Phase { get; init; }

        public double Delay { get; init; }

        public double Life { get; init; }

        /// <summary>Glyph whose live float/shake the block follows.</summary>
        public int GlyphIndex { get; set; }
    }
}

/// <summary>Source block of one dust particle inside the snapshot.</summary>
public readonly record struct DustSourceRect(int X, int Y, int Width, int Height);
