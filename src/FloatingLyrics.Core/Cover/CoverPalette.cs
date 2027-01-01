namespace FloatingLyrics.Core.Cover;

/// <summary>
/// An opaque 8-bit RGB colour. Core keeps its own colour value so cover
/// palette logic never depends on WPF types; the app maps it to its colour
/// type at the boundary.
/// </summary>
public readonly record struct CoverColor(byte Red, byte Green, byte Blue)
{
    /// <summary>Formats the colour as <c>#RRGGBB</c>.</summary>
    public string ToHex() => $"#{Red:X2}{Green:X2}{Blue:X2}";
}

/// <summary>
/// 封面调色板 (cover palette): five readable opaque RGB colours, the primary
/// first followed by four auxiliary colours. Produced by the cover extractor
/// or the built-in <see cref="DemoCoverPalette"/>.
/// </summary>
public readonly record struct CoverPalette(
    CoverColor Primary,
    CoverColor Secondary1,
    CoverColor Secondary2,
    CoverColor Secondary3,
    CoverColor Secondary4)
{
    public const int ColorCount = 5;

    /// <summary>The palette colours in order; the primary is index 0.</summary>
    public IReadOnlyList<CoverColor> Colors => [Primary, Secondary1, Secondary2, Secondary3, Secondary4];

    public CoverColor this[int index] => index switch
    {
        0 => Primary,
        1 => Secondary1,
        2 => Secondary2,
        3 => Secondary3,
        4 => Secondary4,
        _ => throw new ArgumentOutOfRangeException(
            nameof(index),
            index,
            $"A cover palette has exactly {ColorCount} colours."),
    };
}
