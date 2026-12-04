using System.Windows.Controls;
using FloatingLyrics.App.Settings.Controls;
using Wpf.Ui.Controls;

namespace FloatingLyrics.App.Tests.Settings;

public class NumericFieldTests
{
    [StaFact]
    public void Wire_SyncsBothDirections()
    {
        var slider = new Slider { Minimum = 0, Maximum = 10 };
        var box = new NumberBox { Minimum = 0, Maximum = 10 };
        NumericField.Wire(slider, box);

        slider.Value = 5;
        Assert.Equal(5, box.Value);

        box.Value = 7;
        Assert.Equal(7, slider.Value);
    }

    [StaFact]
    public void Wire_AllowsNullBoxValueWithoutChangingSlider()
    {
        var slider = new Slider { Minimum = 0, Maximum = 10, Value = 3 };
        var box = new NumberBox { Minimum = 0, Maximum = 10 };
        NumericField.Wire(slider, box);

        box.Value = null;

        Assert.Equal(3, slider.Value);
    }

    [StaFact]
    public void Wire_ClearingBoxAfterSync_KeepsSliderValue()
    {
        var slider = new Slider { Minimum = 0, Maximum = 10 };
        var box = new NumberBox { Minimum = 0, Maximum = 10 };
        NumericField.Wire(slider, box);

        slider.Value = 5;
        box.Value = null;

        Assert.Equal(5, slider.Value);
    }
}
