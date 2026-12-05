using System.Reflection;
using System.Windows;
using FloatingLyrics.App.Settings.Controls;
using NumericUpDown = HandyControl.Controls.NumericUpDown;

namespace FloatingLyrics.App.Tests.Settings;

/// <summary>
/// Pins the reflection contract behind <see cref="NumericUpDownArrows"/>:
/// HandyControls 3.5.2 exposes the arrow switch only as an internal dependency
/// property, so a package bump that renames it must fail here instead of at
/// runtime in the settings window.
/// </summary>
public class NumericUpDownArrowsTests
{
    private const string PropertyFieldName = "ShowUpDownButtonProperty";

    [Fact]
    public void HandyControlStillExposesTheInternalShowUpDownButtonProperty()
    {
        var field = typeof(NumericUpDown).GetField(
            PropertyFieldName,
            BindingFlags.Static | BindingFlags.NonPublic);

        Assert.NotNull(field);
        Assert.IsType<DependencyProperty>(field!.GetValue(null));
    }

    [StaFact]
    public void Hide_TurnsOffTheBoxesUpDownButtons()
    {
        var box = new NumericUpDown();

        // The internal property defaults to true; the attached flag must flip it.
        Assert.True((bool)box.GetValue(RequireShowUpDownButtonProperty()));

        NumericUpDownArrows.SetHide(box, true);

        Assert.False((bool)box.GetValue(RequireShowUpDownButtonProperty()));
    }

    private static DependencyProperty RequireShowUpDownButtonProperty()
    {
        var field = typeof(NumericUpDown).GetField(
            PropertyFieldName,
            BindingFlags.Static | BindingFlags.NonPublic);

        return Assert.IsType<DependencyProperty>(field?.GetValue(null));
    }
}
