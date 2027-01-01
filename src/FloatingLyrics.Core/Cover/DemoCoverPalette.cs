namespace FloatingLyrics.Core.Cover;

/// <summary>
/// 演示封面调色板 (demo cover palette): the built-in fixed five-colour palette
/// the settings stage and the read-only swatches preview while no real cover
/// palette is available. All five colours are opaque, readable and distinct;
/// the primary comes first.
/// </summary>
public static class DemoCoverPalette
{
    public static CoverPalette Default { get; } = new(
        new CoverColor(0xFF, 0x8A, 0x4C),
        new CoverColor(0x4C, 0xC9, 0xF0),
        new CoverColor(0xF2, 0x5F, 0x8B),
        new CoverColor(0x8F, 0xD9, 0x6A),
        new CoverColor(0xB2, 0x8D, 0xFF));
}
