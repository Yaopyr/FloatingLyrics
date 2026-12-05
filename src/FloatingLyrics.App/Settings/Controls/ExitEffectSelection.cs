using System.Collections.Generic;
using FloatingLyrics.Core.Config;

namespace FloatingLyrics.App.Settings.Controls;

/// <summary>
/// Tracks the multi-select exit effects shown as chips in the animation
/// inspector. At least one effect must stay selected: <see cref="TryToggle"/>
/// refuses to clear the last one, and <see cref="IsLocked"/> reports which chip
/// that is so the panel can keep it checked and explain why it cannot be turned
/// off. Order is the selection order, which is also the order written back to
/// <c>Animation.ExitEffects</c>.
/// </summary>
internal sealed class ExitEffectSelection
{
    private readonly List<ExitEffect> _selected = [];

    /// <summary>Selected effects in selection order.</summary>
    public IReadOnlyList<ExitEffect> Selected => _selected;

    /// <summary>True when this is the only remaining selected effect.</summary>
    public bool IsLocked(ExitEffect effect) =>
        _selected.Count == 1 && _selected[0] == effect;

    /// <summary>
    /// Applies a chip toggle. Returns <c>false</c> when the toggle would clear
    /// the last selected effect; the selection is then left unchanged.
    /// </summary>
    public bool TryToggle(ExitEffect effect, bool on)
    {
        if (on)
        {
            if (!_selected.Contains(effect))
            {
                _selected.Add(effect);
            }

            return true;
        }

        if (!_selected.Contains(effect))
        {
            return true;
        }

        if (_selected.Count == 1)
        {
            return false;
        }

        _selected.Remove(effect);
        return true;
    }

    /// <summary>Replaces the selection, dropping duplicates and keeping order.</summary>
    public void Load(IReadOnlyList<ExitEffect> effects)
    {
        ArgumentNullException.ThrowIfNull(effects);

        // Snapshot first: the caller may pass Selected itself, which clearing
        // the backing list would otherwise empty before it is read.
        var source = new List<ExitEffect>(effects);
        _selected.Clear();
        foreach (var effect in source)
        {
            if (!_selected.Contains(effect))
            {
                _selected.Add(effect);
            }
        }
    }
}
