using System.Linq;

namespace FloatingLyrics.App.Settings.Controls;

/// <summary>
/// Pure state for the custom palette: an ordered list of at most
/// <see cref="MaxColors"/> distinct <c>#RRGGBB</c> colours. Invalid hex is
/// rejected without touching the list; <see cref="Changed"/> fires once per
/// successful mutation. The WPF surface lives in <see cref="PaletteEditorView"/>.
/// </summary>
internal sealed class PaletteEditor
{
    /// <summary>Matches the cap applied by <c>AppConfig.Normalize()</c>.</summary>
    public const int MaxColors = 16;

    private readonly List<string> _colors = [];

    public IReadOnlyList<string> Colors => _colors;

    public bool CanAdd => _colors.Count < MaxColors;

    public event EventHandler<IReadOnlyList<string>>? Changed;

    /// <summary>Appends a colour; returns false for invalid hex, duplicates or a full palette.</summary>
    public bool TryAdd(string hex)
    {
        if (!CanAdd || !TryNormalize(hex, out var normalized) || Contains(normalized))
        {
            return false;
        }

        _colors.Add(normalized);
        RaiseChanged();
        return true;
    }

    /// <summary>Replaces the colour at <paramref name="index"/>; invalid values leave the list untouched.</summary>
    public bool TryUpdate(int index, string hex)
    {
        if (!IsIndex(index) || !TryNormalize(hex, out var normalized))
        {
            return false;
        }

        if (string.Equals(_colors[index], normalized, StringComparison.OrdinalIgnoreCase))
        {
            return true;
        }

        if (Contains(normalized))
        {
            return false;
        }

        _colors[index] = normalized;
        RaiseChanged();
        return true;
    }

    public void RemoveAt(int index)
    {
        if (!IsIndex(index))
        {
            return;
        }

        _colors.RemoveAt(index);
        RaiseChanged();
    }

    /// <summary>Moves the colour at <paramref name="fromIndex"/> so it ends up at <paramref name="toIndex"/>.</summary>
    public void Move(int fromIndex, int toIndex)
    {
        if (!IsIndex(fromIndex) || !IsIndex(toIndex) || fromIndex == toIndex)
        {
            return;
        }

        var color = _colors[fromIndex];
        _colors.RemoveAt(fromIndex);
        _colors.Insert(toIndex, color);
        RaiseChanged();
    }

    /// <summary>
    /// Replaces the whole list with the valid, distinct entries of
    /// <paramref name="colors"/> in their original order, capped at
    /// <see cref="MaxColors"/>.
    /// </summary>
    public void Load(IReadOnlyList<string> colors)
    {
        ArgumentNullException.ThrowIfNull(colors);

        _colors.Clear();
        foreach (var color in colors)
        {
            if (!TryNormalize(color, out var normalized) || Contains(normalized))
            {
                continue;
            }

            _colors.Add(normalized);
            if (_colors.Count == MaxColors)
            {
                break;
            }
        }

        RaiseChanged();
    }

    private bool Contains(string hex) =>
        _colors.Any(color => string.Equals(color, hex, StringComparison.OrdinalIgnoreCase));

    private bool IsIndex(int index) => index >= 0 && index < _colors.Count;

    private static bool TryNormalize(string? hex, out string normalized)
    {
        if (ColorHex.TryParse(hex, out var color))
        {
            normalized = ColorHex.ToHex(color);
            return true;
        }

        normalized = string.Empty;
        return false;
    }

    private void RaiseChanged() => Changed?.Invoke(this, _colors);
}
