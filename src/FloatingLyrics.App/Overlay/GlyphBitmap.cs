namespace FloatingLyrics.App.Overlay;

/// <summary>
/// One baked glyph as raw premultiplied BGRA32 pixels. Keeping the pixels
/// instead of a <c>RenderTargetBitmap</c> lets the GC account for the memory and
/// avoids native bitmap resources lingering in generation 2 while lyrics play.
/// </summary>
public sealed class GlyphBitmap
{
    public GlyphBitmap(byte[] pixels, int pixelWidth, int pixelHeight, double width, double height)
    {
        ArgumentNullException.ThrowIfNull(pixels);
        ArgumentOutOfRangeException.ThrowIfLessThan(pixelWidth, 1);
        ArgumentOutOfRangeException.ThrowIfLessThan(pixelHeight, 1);

        var required = (long)pixelWidth * pixelHeight * 4;
        if (pixels.Length < required)
        {
            throw new ArgumentException(
                "The pixel buffer is smaller than the bitmap's pixel size.",
                nameof(pixels));
        }

        Pixels = pixels;
        PixelWidth = pixelWidth;
        PixelHeight = pixelHeight;
        Width = width;
        Height = height;
    }

    /// <summary>
    /// Top-down premultiplied BGRA32 pixels, length <c>PixelWidth * PixelHeight * 4</c>.
    /// </summary>
    public byte[] Pixels { get; }

    public int PixelWidth { get; }

    public int PixelHeight { get; }

    /// <summary>Glyph width in DIPs: the device pixel width over the bake DPI scale.</summary>
    public double Width { get; }

    /// <summary>Glyph height in DIPs: the device pixel height over the bake DPI scale.</summary>
    public double Height { get; }
}
