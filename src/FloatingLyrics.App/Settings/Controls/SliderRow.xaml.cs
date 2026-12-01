using System.Globalization;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;
using KeyEventArgs = System.Windows.Input.KeyEventArgs;
using UserControl = System.Windows.Controls.UserControl;

namespace FloatingLyrics.App.Settings.Controls;

/// <summary>
/// Slider with a synced numeric input. The slider and the text box both write
/// <see cref="Value"/>; committing the text box clamps the number to the
/// allowed range and reformats it with <see cref="ValueFormat"/>.
/// </summary>
public partial class SliderRow : UserControl
{
    public static readonly DependencyProperty MinimumProperty = DependencyProperty.Register(
        nameof(Minimum),
        typeof(double),
        typeof(SliderRow),
        new PropertyMetadata(0d, OnMinimumChanged));

    public static readonly DependencyProperty MaximumProperty = DependencyProperty.Register(
        nameof(Maximum),
        typeof(double),
        typeof(SliderRow),
        new PropertyMetadata(100d, OnMaximumChanged));

    public static readonly DependencyProperty ValueProperty = DependencyProperty.Register(
        nameof(Value),
        typeof(double),
        typeof(SliderRow),
        new FrameworkPropertyMetadata(
            0d,
            FrameworkPropertyMetadataOptions.BindsTwoWayByDefault,
            OnValueChanged,
            CoerceValue));

    public static readonly DependencyProperty UnitProperty = DependencyProperty.Register(
        nameof(Unit),
        typeof(string),
        typeof(SliderRow),
        new PropertyMetadata(string.Empty, OnUnitChanged));

    public static readonly DependencyProperty ValueFormatProperty = DependencyProperty.Register(
        nameof(ValueFormat),
        typeof(string),
        typeof(SliderRow),
        new PropertyMetadata("0.##", OnValueFormatChanged));

    public static readonly DependencyProperty StepProperty = DependencyProperty.Register(
        nameof(Step),
        typeof(double),
        typeof(SliderRow),
        new PropertyMetadata(0d, OnStepChanged));

    public static readonly DependencyProperty AccessibleNameProperty = DependencyProperty.Register(
        nameof(AccessibleName),
        typeof(string),
        typeof(SliderRow),
        new PropertyMetadata(string.Empty, OnAccessibleNameChanged));

    private bool _syncing;
    private bool _updatingText;
    private bool _inputDirty;

    public SliderRow()
    {
        InitializeComponent();
        ApplyRange();
        UpdateText();
        ApplyUnit();
    }

    public event EventHandler<double>? ValueChanged;

    public double Minimum
    {
        get => (double)GetValue(MinimumProperty);
        set => SetValue(MinimumProperty, value);
    }

    public double Maximum
    {
        get => (double)GetValue(MaximumProperty);
        set => SetValue(MaximumProperty, value);
    }

    public double Value
    {
        get => (double)GetValue(ValueProperty);
        set => SetValue(ValueProperty, value);
    }

    public string Unit
    {
        get => (string)GetValue(UnitProperty);
        set => SetValue(UnitProperty, value);
    }

    public string ValueFormat
    {
        get => (string)GetValue(ValueFormatProperty);
        set => SetValue(ValueFormatProperty, value);
    }

    public double Step
    {
        get => (double)GetValue(StepProperty);
        set => SetValue(StepProperty, value);
    }

    public string AccessibleName
    {
        get => (string)GetValue(AccessibleNameProperty);
        set => SetValue(AccessibleNameProperty, value);
    }

    private static void OnMinimumChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        var row = (SliderRow)d;
        var minimum = (double)e.NewValue;
        if (minimum > row.Maximum)
        {
            row.SetCurrentValue(MaximumProperty, minimum);
        }

        row.ApplyRange();
    }

    private static void OnMaximumChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        var row = (SliderRow)d;
        var maximum = (double)e.NewValue;
        if (maximum < row.Minimum)
        {
            row.SetCurrentValue(MinimumProperty, maximum);
        }

        row.ApplyRange();
    }

    private static object CoerceValue(DependencyObject d, object baseValue)
    {
        var row = (SliderRow)d;
        var value = (double)baseValue;
        if (double.IsNaN(value) || double.IsInfinity(value))
        {
            return row.Minimum;
        }

        var lower = Math.Min(row.Minimum, row.Maximum);
        var upper = Math.Max(row.Minimum, row.Maximum);
        return Math.Clamp(value, lower, upper);
    }

    private static void OnValueChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        var row = (SliderRow)d;
        var value = (double)e.NewValue;
        row.UpdateText();

        if (row.Slider is not null && !row._syncing)
        {
            row._syncing = true;
            try
            {
                if (Math.Abs(row.Slider.Value - value) > 1e-9)
                {
                    row.Slider.Value = value;
                }
            }
            finally
            {
                row._syncing = false;
            }
        }

        row.ValueChanged?.Invoke(row, value);
    }

    private static void OnUnitChanged(DependencyObject d, DependencyPropertyChangedEventArgs e) =>
        ((SliderRow)d).ApplyUnit();

    private static void OnValueFormatChanged(DependencyObject d, DependencyPropertyChangedEventArgs e) =>
        ((SliderRow)d).UpdateText();

    private static void OnStepChanged(DependencyObject d, DependencyPropertyChangedEventArgs e) =>
        ((SliderRow)d).ApplyStep();

    private static void OnAccessibleNameChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        var row = (SliderRow)d;
        var name = e.NewValue as string ?? string.Empty;
        AutomationProperties.SetName(row, name);

        // Screen readers land on the focusable children, not the row container.
        if (row.Slider is not null)
        {
            AutomationProperties.SetName(row.Slider, name);
        }

        if (row.ValueInput is not null)
        {
            AutomationProperties.SetName(
                row.ValueInput,
                string.IsNullOrWhiteSpace(name) ? "数值输入" : $"{name}（数值输入）");
        }
    }

    private void ApplyRange()
    {
        if (Slider is null)
        {
            return;
        }

        var lower = Math.Min(Minimum, Maximum);
        var upper = Math.Max(Minimum, Maximum);
        Slider.Maximum = upper;
        Slider.Minimum = lower;

        ApplyStep();
        CoerceValue(ValueProperty);
    }

    /// <summary>
    /// A positive <see cref="Step"/> makes the slider snap to whole steps;
    /// otherwise the track stays continuous. Stored values are not re-snapped
    /// here, only new drags and text commits go through the step.
    /// </summary>
    private void ApplyStep()
    {
        if (Slider is null)
        {
            return;
        }

        if (Step > 0)
        {
            Slider.IsSnapToTickEnabled = true;
            Slider.TickFrequency = Step;
            Slider.SmallChange = Step;
            Slider.LargeChange = Step * 10;
            return;
        }

        Slider.IsSnapToTickEnabled = false;
        var range = Math.Max(Math.Max(Minimum, Maximum) - Math.Min(Minimum, Maximum), 1e-6);
        Slider.SmallChange = range / 100;
        Slider.LargeChange = range / 10;
    }

    private void ApplyUnit()
    {
        UnitText.Text = Unit;
        UnitText.Visibility = string.IsNullOrWhiteSpace(Unit)
            ? Visibility.Collapsed
            : Visibility.Visible;
    }

    private void OnSliderValueChanged(object sender, RoutedPropertyChangedEventArgs<double> e)
    {
        if (_syncing)
        {
            return;
        }

        SetCurrentValue(ValueProperty, SliderStep.Round(e.NewValue, Step));
    }

    private void UpdateText()
    {
        if (ValueInput is null)
        {
            return;
        }

        // Programmatic text refresh is not a user edit, so it must not mark
        // the input dirty; the formatted value is also the new baseline.
        _updatingText = true;
        try
        {
            ValueInput.Text = FormatValue(Value);
            _inputDirty = false;
        }
        finally
        {
            _updatingText = false;
        }
    }

    private string FormatValue(double value)
    {
        var format = string.IsNullOrWhiteSpace(ValueFormat) ? "0.##" : ValueFormat;
        try
        {
            return value.ToString(format, CultureInfo.CurrentCulture);
        }
        catch (FormatException)
        {
            return value.ToString("0.##", CultureInfo.CurrentCulture);
        }
    }

    private void OnValueInputTextChanged(object sender, TextChangedEventArgs e)
    {
        if (_updatingText || _syncing)
        {
            return;
        }

        _inputDirty = true;
    }

    private void OnValueInputLostFocus(object sender, RoutedEventArgs e) => CommitInput();

    private void OnValueInputKeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Enter)
        {
            CommitInput();
            e.Handled = true;
        }
        else if (e.Key == Key.Escape)
        {
            UpdateText();
            e.Handled = true;
        }
    }

    /// <summary>
    /// Commits the numeric box only when the user actually edited it. Merely
    /// tabbing through must not round the stored value to the displayed
    /// precision (27.4 shown as "27" stays 27.4 in the config).
    /// </summary>
    private void CommitInput()
    {
        if (!_inputDirty)
        {
            return;
        }

        _inputDirty = false;
        if (TryParse(ValueInput.Text, out var value))
        {
            SetCurrentValue(ValueProperty, SliderStep.Snap(value, Minimum, Maximum, Step));
        }

        UpdateText();
    }

    private static bool TryParse(string text, out double value)
    {
        var candidate = text.Trim();
        if (double.TryParse(candidate, NumberStyles.Float, CultureInfo.CurrentCulture, out value))
        {
            return true;
        }

        return double.TryParse(candidate, NumberStyles.Float, CultureInfo.InvariantCulture, out value);
    }
}
