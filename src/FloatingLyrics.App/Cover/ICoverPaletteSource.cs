using FloatingLyrics.Core.Cover;

namespace FloatingLyrics.App.Cover;

/// <summary>
/// Injectable source of the current 封面调色板, shared by the settings stage
/// and the appearance swatches (and wired to the player in a later slice).
/// <see cref="Current"/> is null when there is no palette — no playback, no
/// cover, or a failed extraction — in which case consumers fall back to the
/// 演示封面调色板.
/// </summary>
public interface ICoverPaletteSource
{
    /// <summary>The palette in use right now, or null when none is available.</summary>
    CoverPalette? Current { get; }

    /// <summary>Raised on the UI thread after <see cref="Current"/> changed.</summary>
    event Action? Changed;
}
