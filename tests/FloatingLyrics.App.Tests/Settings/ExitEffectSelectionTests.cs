using System.Collections.Generic;
using FloatingLyrics.App.Settings.Controls;
using FloatingLyrics.Core.Config;

namespace FloatingLyrics.App.Tests.Settings;

/// <summary>
/// The pure multi-select state behind the exit-effect chips: at least one effect
/// must stay selected, the last one reports as locked, and loading keeps the
/// stored order without duplicates.
/// </summary>
public class ExitEffectSelectionTests
{
    [Fact]
    public void TryToggle_RemovingTheLastSelectedEffectReturnsFalseAndKeepsIt()
    {
        var selection = new ExitEffectSelection();
        selection.Load([ExitEffect.Fade]);

        var changed = selection.TryToggle(ExitEffect.Fade, on: false);

        Assert.False(changed);
        Assert.Equal(new[] { ExitEffect.Fade }, selection.Selected);
    }

    [Fact]
    public void IsLocked_IsTrueOnlyForTheSingleRemainingEffect()
    {
        var selection = new ExitEffectSelection();
        selection.Load([ExitEffect.Fade, ExitEffect.Dust]);

        Assert.False(selection.IsLocked(ExitEffect.Fade));
        Assert.False(selection.IsLocked(ExitEffect.Dust));

        Assert.True(selection.TryToggle(ExitEffect.Dust, on: false));
        Assert.True(selection.IsLocked(ExitEffect.Fade));
        Assert.False(selection.IsLocked(ExitEffect.Dust));

        // An unchecked option stays selectable while one effect is locked.
        Assert.True(selection.TryToggle(ExitEffect.Dust, on: true));
        Assert.False(selection.IsLocked(ExitEffect.Fade));
    }

    [Fact]
    public void Load_DeduplicatesAndPreservesOrder()
    {
        var selection = new ExitEffectSelection();

        selection.Load([ExitEffect.Dust, ExitEffect.Fade, ExitEffect.Dust, ExitEffect.Scatter]);

        Assert.Equal(
            new[] { ExitEffect.Dust, ExitEffect.Fade, ExitEffect.Scatter },
            selection.Selected);
    }

    [Fact]
    public void Load_AcceptsTheCurrentSelectionAsInput()
    {
        var selection = new ExitEffectSelection();
        selection.Load([ExitEffect.Fade, ExitEffect.Dust]);

        // Passing Selected back in must not clear the backing list first.
        selection.Load(selection.Selected);

        Assert.Equal(new[] { ExitEffect.Fade, ExitEffect.Dust }, selection.Selected);
    }

    [Fact]
    public void Toggle_AddsAndRemovesInSelectionOrder()
    {
        var selection = new ExitEffectSelection();
        selection.Load([ExitEffect.Scatter]);

        Assert.True(selection.TryToggle(ExitEffect.Dust, on: true));
        Assert.True(selection.TryToggle(ExitEffect.Fade, on: true));
        Assert.Equal(
            new[] { ExitEffect.Scatter, ExitEffect.Dust, ExitEffect.Fade },
            selection.Selected);

        Assert.True(selection.TryToggle(ExitEffect.Dust, on: false));
        Assert.Equal(new[] { ExitEffect.Scatter, ExitEffect.Fade }, selection.Selected);
    }
}
