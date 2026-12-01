using System.Windows.Media;
using FloatingLyrics.App.Settings.Controls;

namespace FloatingLyrics.App.Tests.Settings;

/// <summary>
/// Pure helpers behind the settings controls: slider step snapping, the
/// #RRGGBB parser shared by the colour picker, and the hotkey dirty flag.
/// </summary>
public class ControlLogicTests
{
    [Theory]
    [InlineData(27.4, 1.0, 27.0)]
    [InlineData(27.6, 1.0, 28.0)]
    [InlineData(-0.4, 1.0, 0.0)]
    [InlineData(4.6, 2.0, 4.0)]
    public void Round_ReturnsNearestMultipleOfStep(double value, double step, double expected)
    {
        Assert.Equal(expected, SliderStep.Round(value, step));
    }

    [Theory]
    [InlineData(0.0)]
    [InlineData(-2.5)]
    public void Round_WithNonPositiveStep_ReturnsValueUnchanged(double step)
    {
        Assert.Equal(12.34, SliderStep.Round(12.34, step));
    }

    [Fact]
    public void Snap_RoundsToStepAndClampsToRange()
    {
        Assert.Equal(10, SliderStep.Snap(10.4, 0, 100, 1));
        Assert.Equal(0, SliderStep.Snap(-5, 0, 100, 1));
        Assert.Equal(100, SliderStep.Snap(150, 0, 100, 1));

        // Reversed bounds behave like Min/Max, matching SliderRow.
        Assert.Equal(6, SliderStep.Snap(5.6, 10, 0, 1));
    }

    [Fact]
    public void ColorHex_ParsesHashPrefixedColourCaseInsensitively()
    {
        Assert.True(ColorHex.TryParse("#12abEF", out var color));
        Assert.Equal(Color.FromRgb(0x12, 0xAB, 0xEF), color);
        Assert.Equal("#12ABEF", ColorHex.ToHex(color));

        Assert.True(ColorHex.TryParse("12abEF", out _));
    }

    [Theory]
    [InlineData("#12ab")]
    [InlineData("zzzzzz")]
    public void ColorHex_RejectsMalformedValues(string text)
    {
        Assert.False(ColorHex.TryParse(text, out _));
    }

    [Fact]
    public void HotkeyEditState_ExternalValueClearsTheDirtyFlag()
    {
        var state = new HotkeyEditState();
        Assert.False(state.IsDirty);

        state.MarkEdited();
        Assert.True(state.IsDirty);

        state.SetExternalValue();
        Assert.False(state.IsDirty);
    }

    [Theory]
    [InlineData(true, true, true)]
    [InlineData(true, false, true)]
    [InlineData(false, true, false)]
    [InlineData(false, false, true)]
    public void ShouldApply_ForcedLoadWinsAndDirtyBoxesAreKept(bool force, bool isDirty, bool expected)
    {
        Assert.Equal(expected, HotkeyLoadPolicy.ShouldApply(force, isDirty));
    }
}
