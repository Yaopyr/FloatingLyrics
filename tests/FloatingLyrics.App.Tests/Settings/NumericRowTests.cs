using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using FloatingLyrics.App.Settings.Controls;
using HandyControl.Controls;
using TextBox = System.Windows.Controls.TextBox;

namespace FloatingLyrics.App.Tests.Settings;

public class NumericRowTests
{
    [StaFact]
    public void Wire_SliderChangeUpdatesBox()
    {
        var (slider, box) = Create();

        slider.Value = 5;

        Assert.Equal(5, box.Value);
    }

    [StaFact]
    public void Wire_BoxChangeUpdatesSlider()
    {
        var (slider, box) = Create();

        box.Value = 7;

        Assert.Equal(7, slider.Value);
    }

    [StaFact]
    public void Wire_BoxValueOutsideSliderRangeIsClamped()
    {
        var slider = new Slider { Minimum = 0, Maximum = 10 };
        var box = new NumericUpDown { Minimum = 0, Maximum = 100 };
        NumericRow.Wire(slider, box);

        box.Value = 50;

        Assert.Equal(10, slider.Value);
        Assert.Equal(10, box.Value);
    }

    [StaFact]
    public void Wire_EmptyOrInvalidTextLeavesSliderValueUntouched()
    {
        var slider = new Slider { Minimum = 0, Maximum = 10, Value = 3 };
        var box = new NumericUpDown { Minimum = 0, Maximum = 10, Value = 3 };
        ApplyTextBoxTemplate(box);
        NumericRow.Wire(slider, box);

        var textBox = FindTextBox(box);
        textBox.Text = string.Empty;
        Assert.Equal(3, slider.Value);

        textBox.Text = "not a number";
        Assert.Equal(3, slider.Value);
        Assert.Equal(3, box.Value);
    }

    [StaFact]
    public void Wire_ClearingBoxThenLosingFocusKeepsSliderValue()
    {
        var (slider, box) = CreateWithTemplate(42);
        var textBox = FindTextBox(box);

        textBox.Text = string.Empty;
        RaisePreviewLostFocus(textBox);

        // HandyControl's TextBox_LostFocus commits 0 for an empty box. Its
        // template-part handlers are not attached in this offscreen host, so
        // apply the same Value change the control would raise.
        box.Value = 0;
        Assert.Equal(42, slider.Value);

        RaiseLostFocus(textBox);

        Assert.Equal(42, slider.Value);
        Assert.Equal(42, box.Value);
    }

    [StaFact]
    public void Wire_InvalidTextThenLosingFocusKeepsSliderValue()
    {
        var (slider, box) = CreateWithTemplate(42);
        var textBox = FindTextBox(box);

        textBox.Text = "not a number";
        RaisePreviewLostFocus(textBox);
        RaiseLostFocus(textBox);

        Assert.Equal(42, slider.Value);
        Assert.Equal(42, box.Value);
    }

    [StaFact]
    public void Wire_TypedZeroStillUpdatesSlider()
    {
        var (slider, box) = CreateWithTemplate(42);
        var textBox = FindTextBox(box);

        textBox.Text = "0";
        RaisePreviewLostFocus(textBox);

        // The value NumericUpDown parses from the valid text "0".
        box.Value = 0;
        RaiseLostFocus(textBox);

        Assert.Equal(0, slider.Value);
        Assert.Equal(0, box.Value);
    }

    [StaFact]
    public void Wire_ExternalAssignmentsDoNotEchoBack()
    {
        var (slider, box) = Create();
        var sliderChanges = 0;
        var boxChanges = 0;
        slider.ValueChanged += (_, _) => sliderChanges++;
        box.ValueChanged += (_, _) => boxChanges++;

        slider.Value = 4;
        box.Value = 6;

        Assert.Equal(6, slider.Value);
        Assert.Equal(6, box.Value);
        Assert.Equal(2, sliderChanges);
        Assert.Equal(2, boxChanges);
    }

    private static (Slider Slider, NumericUpDown Box) Create()
    {
        var slider = new Slider { Minimum = 0, Maximum = 10 };
        var box = new NumericUpDown { Minimum = 0, Maximum = 10 };
        NumericRow.Wire(slider, box);
        return (slider, box);
    }

    private static (Slider Slider, NumericUpDown Box) CreateWithTemplate(double value)
    {
        var slider = new Slider { Minimum = 0, Maximum = 100, Value = value };
        var box = new NumericUpDown { Minimum = 0, Maximum = 100, Value = value };
        ApplyTextBoxTemplate(box);
        NumericRow.Wire(slider, box);
        return (slider, box);
    }

    // Real keyboard focus cannot be granted without an active window, so the
    // focus-loss path is driven with the same tunneling keyboard preview event
    // and bubbling logical LostFocus event the input stack raises.
    private static void RaisePreviewLostFocus(TextBox textBox) =>
        textBox.RaiseEvent(CreateFocusEventArgs(UIElement.PreviewLostKeyboardFocusEvent, textBox));

    private static void RaiseLostFocus(TextBox textBox) =>
        textBox.RaiseEvent(new RoutedEventArgs(UIElement.LostFocusEvent, textBox));

    private static KeyboardFocusChangedEventArgs CreateFocusEventArgs(RoutedEvent routedEvent, TextBox textBox) =>
        new(Keyboard.PrimaryDevice, Environment.TickCount, textBox, null)
        {
            RoutedEvent = routedEvent,
        };

    // NumericUpDown.Value is a non-nullable double, so an empty box is only
    // observable through its inner TextBox. A minimal template exposes the
    // PART_TextBox that the control's own handlers are attached to.
    private static void ApplyTextBoxTemplate(NumericUpDown box)
    {
        var template = new ControlTemplate(typeof(NumericUpDown));
        var textBox = new FrameworkElementFactory(typeof(TextBox));
        textBox.Name = "PART_TextBox";
        template.VisualTree = textBox;
        box.Template = template;
        box.ApplyTemplate();
    }

    private static TextBox FindTextBox(NumericUpDown box) =>
        Assert.IsType<TextBox>(box.Template.FindName("PART_TextBox", box));
}
