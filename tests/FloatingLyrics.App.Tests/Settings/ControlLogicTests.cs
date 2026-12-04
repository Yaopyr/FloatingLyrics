using System.Windows.Media;
using FloatingLyrics.App.Settings.Controls;

namespace FloatingLyrics.App.Tests.Settings;

/// <summary>
/// Pure helpers behind the settings controls: the #RRGGBB parser shared by
/// the colour field, and the hotkey dirty flag.
/// </summary>
public class ControlLogicTests
{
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
