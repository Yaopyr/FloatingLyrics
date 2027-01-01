using FloatingLyrics.Core.Cover;

namespace FloatingLyrics.App.Cover;

/// <summary>
/// Mutable <see cref="ICoverPaletteSource"/>: the owner assigns
/// <see cref="Current"/> when the track's palette changes and every consumer
/// is notified through <see cref="Changed"/>. A null assignment clears the
/// palette (stop playback, missing cover). Assigning the same palette twice is
/// silent.
/// </summary>
public sealed class CoverPaletteSource : ICoverPaletteSource
{
    private CoverPalette? _current;

    public CoverPalette? Current
    {
        get => _current;
        set
        {
            if (Nullable.Equals(_current, value))
            {
                return;
            }

            _current = value;
            Changed?.Invoke();
        }
    }

    public event Action? Changed;
}
