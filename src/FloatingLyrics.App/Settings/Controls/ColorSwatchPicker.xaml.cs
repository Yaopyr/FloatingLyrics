using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using Button = System.Windows.Controls.Button;
using Color = System.Windows.Media.Color;
using KeyEventArgs = System.Windows.Input.KeyEventArgs;
using UserControl = System.Windows.Controls.UserControl;

namespace FloatingLyrics.App.Settings.Controls;

/// <summary>
/// Colour picker with twelve presets, a live preview and a #RRGGBB field.
/// Invalid text is flagged with a red outline and a hint instead of being
/// committed, so the bound value always stays a valid RGB colour.
/// </summary>
public partial class ColorSwatchPicker : UserControl
{
    private static readonly string[] Presets =
    [
        "#FFFFFF",
        "#F2F5F9",
        "#FFD166",
        "#FF8A5C",
        "#FF6B9A",
        "#E85D75",
        "#7BD88F",
        "#66D9C8",
        "#4FC3F7",
        "#7C9CFF",
        "#B58CFF",
        "#9AA4B2",
    ];

    public static readonly DependencyProperty SelectedColorProperty = DependencyProperty.Register(
        nameof(SelectedColor),
        typeof(Color),
        typeof(ColorSwatchPicker),
        new FrameworkPropertyMetadata(
            Colors.White,
            FrameworkPropertyMetadataOptions.BindsTwoWayByDefault,
            OnSelectedColorChanged));

    public static readonly DependencyProperty AccessibleNameProperty = DependencyProperty.Register(
        nameof(AccessibleName),
        typeof(string),
        typeof(ColorSwatchPicker),
        new PropertyMetadata(string.Empty, OnAccessibleNameChanged));

    public static readonly DependencyProperty HasErrorProperty = DependencyProperty.Register(
        nameof(HasError),
        typeof(bool),
        typeof(ColorSwatchPicker),
        new PropertyMetadata(false, OnHasErrorChanged));

    private readonly List<Button> _swatchButtons = [];

    public ColorSwatchPicker()
    {
        InitializeComponent();
        BuildSwatches();
        SyncUi();
    }

    public event EventHandler<Color>? ColorChanged;

    public Color SelectedColor
    {
        get => (Color)GetValue(SelectedColorProperty);
        set => SetValue(SelectedColorProperty, value);
    }

    public string AccessibleName
    {
        get => (string)GetValue(AccessibleNameProperty);
        set => SetValue(AccessibleNameProperty, value);
    }

    public bool HasError
    {
        get => (bool)GetValue(HasErrorProperty);
        set => SetValue(HasErrorProperty, value);
    }

    private static void OnSelectedColorChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        var picker = (ColorSwatchPicker)d;
        picker.SetCurrentValue(HasErrorProperty, false);
        picker.SyncUi();
        picker.ColorChanged?.Invoke(picker, (Color)e.NewValue);
    }

    private static void OnAccessibleNameChanged(DependencyObject d, DependencyPropertyChangedEventArgs e) =>
        AutomationProperties.SetName(d, e.NewValue as string ?? string.Empty);

    private static void OnHasErrorChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        var picker = (ColorSwatchPicker)d;
        var visibility = (bool)e.NewValue ? Visibility.Visible : Visibility.Collapsed;
        if (picker.ErrorBorder is not null)
        {
            picker.ErrorBorder.Visibility = visibility;
        }

        if (picker.ErrorHint is not null)
        {
            picker.ErrorHint.Visibility = visibility;
        }
    }

    private void BuildSwatches()
    {
        var style = (Style)Resources["PickerSwatch"];
        foreach (var hex in Presets)
        {
            if (!ColorHex.TryParse(hex, out var color))
            {
                continue;
            }

            var brush = new SolidColorBrush(color);
            brush.Freeze();

            var button = new Button
            {
                Style = style,
                Background = brush,
                CommandParameter = hex,
                ToolTip = hex,
            };
            button.Click += OnSwatchClick;
            AutomationProperties.SetName(button, $"颜色 {hex}");

            SwatchPanel.Children.Add(button);
            _swatchButtons.Add(button);
        }
    }

    private void OnSwatchClick(object sender, RoutedEventArgs e)
    {
        if (sender is Button { CommandParameter: string hex } && ColorHex.TryParse(hex, out var color))
        {
            SetCurrentValue(HasErrorProperty, false);
            SetCurrentValue(SelectedColorProperty, color);

            // Clicking the already-selected swatch does not raise the DP change,
            // so refresh the text/error state explicitly after invalid input.
            HexInput.Text = ColorHex.ToHex(color);
        }
    }

    private void SyncUi()
    {
        if (Preview is null)
        {
            return;
        }

        var color = SelectedColor;
        var brush = new SolidColorBrush(color);
        brush.Freeze();
        Preview.Background = brush;

        var hex = ColorHex.ToHex(color);
        if (!HexInput.IsKeyboardFocusWithin)
        {
            HexInput.Text = hex;
        }

        foreach (var button in _swatchButtons)
        {
            button.Tag = string.Equals(button.CommandParameter as string, hex, StringComparison.OrdinalIgnoreCase)
                ? "selected"
                : null;
        }
    }

    private void OnHexLostFocus(object sender, KeyboardFocusChangedEventArgs e) => CommitHex();

    private void OnHexKeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Enter)
        {
            CommitHex();
            e.Handled = true;
        }
        else if (e.Key == Key.Escape)
        {
            SetCurrentValue(HasErrorProperty, false);
            HexInput.Text = ColorHex.ToHex(SelectedColor);
            e.Handled = true;
        }
    }

    private void CommitHex()
    {
        if (ColorHex.TryParse(HexInput.Text, out var color))
        {
            SetCurrentValue(HasErrorProperty, false);
            SetCurrentValue(SelectedColorProperty, color);
            HexInput.Text = ColorHex.ToHex(color);
        }
        else
        {
            // Invalid input never replaces the current colour; the typed text
            // stays visible so the user can fix it.
            SetCurrentValue(HasErrorProperty, true);
        }
    }
}
