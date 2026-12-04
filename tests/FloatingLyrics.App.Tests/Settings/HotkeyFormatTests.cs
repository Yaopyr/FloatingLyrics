using System.Windows.Input;
using FloatingLyrics.App.Settings.Controls;

namespace FloatingLyrics.App.Tests.Settings;

public class HotkeyFormatTests
{
    [Fact]
    public void BuildCombination_UsesCtrlAltShiftWinOrder()
    {
        var modifiers = ModifierKeys.Control | ModifierKeys.Alt | ModifierKeys.Shift | ModifierKeys.Windows;
        Assert.Equal("Ctrl+Alt+Shift+Win+L", HotkeyFormat.BuildCombination(modifiers, Key.L));
    }

    [Fact]
    public void BuildCombination_MapsDigitKeysToPlainDigits()
    {
        Assert.Equal("Ctrl+1", HotkeyFormat.BuildCombination(ModifierKeys.Control, Key.D1));
    }

    [Fact]
    public void BuildCombination_ReturnsNullForUnstorableKeys()
    {
        Assert.Null(HotkeyFormat.BuildCombination(ModifierKeys.Control, Key.ImeProcessed));
        Assert.Null(HotkeyFormat.BuildCombination(ModifierKeys.Control, Key.None));
    }

    [Fact]
    public void BuildCombination_WithoutModifiersStillReturnsTheKeyToken()
    {
        Assert.Equal("L", HotkeyFormat.BuildCombination(ModifierKeys.None, Key.L));
    }
}
