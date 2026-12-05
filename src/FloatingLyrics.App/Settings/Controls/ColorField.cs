using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using Brushes = System.Windows.Media.Brushes;
using Button = System.Windows.Controls.Button;
using Color = System.Windows.Media.Color;
using KeyEventArgs = System.Windows.Input.KeyEventArgs;
using Panel = System.Windows.Controls.Panel;
using TextBlock = System.Windows.Controls.TextBlock;
using TextBox = System.Windows.Controls.TextBox;

namespace FloatingLyrics.App.Settings.Controls;

/// <summary>
/// Wraps an existing hex TextBox, a preset swatch Panel and an error TextBlock.
/// Presets and committed hex input raise <see cref="ColorChanged"/>; external
/// <see cref="SelectedColor"/> assignments only refresh the UI. Invalid hex
/// shows the error row without changing the current colour. An optional
/// preview button opens the visual picker and mirrors the current colour.
/// </summary>
internal sealed class ColorField : IDisposable
{
    private readonly TextBox _hexBox;
    private readonly TextBlock _errorText;
    private readonly Button? _previewButton;
    private readonly ColorPickerPopup? _picker;
    private Color _selectedColor = Colors.White;

    public ColorField(
        TextBox hexBox,
        Panel swatchPanel,
        TextBlock errorText,
        Button? previewButton = null)
    {
        _hexBox = hexBox;
        _errorText = errorText;
        _previewButton = previewButton;

        hexBox.KeyDown += OnHexKeyDown;
        hexBox.LostKeyboardFocus += OnHexLostKeyboardFocus;

        if (previewButton is not null)
        {
            _picker = new ColorPickerPopup();
            _picker.Confirmed += OnPickerConfirmed;
            previewButton.Click += OnPreviewClick;
        }

        swatchPanel.Children.Clear();
        foreach (var hex in ColorPresets.Hex)
        {
            if (!ColorHex.TryParse(hex, out var color))
            {
                continue;
            }

            var button = new Button
            {
                Width = 26,
                Height = 26,
                Padding = new Thickness(0),
                Background = Brushes.Transparent,
                BorderThickness = new Thickness(0),
                ToolTip = hex,
                Content = new Border
                {
                    Width = 22,
                    Height = 22,
                    Background = CreateBrush(color),
                    CornerRadius = new CornerRadius(4),
                },
            };
            button.Click += (_, _) => ApplyUserColor(color);
            AutomationProperties.SetName(button, $"颜色 {hex}");

            swatchPanel.Children.Add(button);
        }

        RefreshUi();
    }

    public event EventHandler<Color>? ColorChanged;

    public Color SelectedColor
    {
        get => _selectedColor;
        set
        {
            _selectedColor = value;
            RefreshUi();
        }
    }

    internal static IReadOnlyList<string> Presets => ColorPresets.Hex;

    /// <summary>Commits a colour chosen in the visual picker through the normal change path.</summary>
    internal void ApplyPickedColor(Color color) => ApplyUserColor(color);

    public void Dispose()
    {
        if (_previewButton is not null)
        {
            _previewButton.Click -= OnPreviewClick;
        }

        if (_picker is not null)
        {
            _picker.Confirmed -= OnPickerConfirmed;
            _picker.Dispose();
        }
    }

    /// <summary>
    /// Commits the typed hex on Enter or focus loss. On invalid input the text
    /// stays visible for correction and the current colour is kept.
    /// </summary>
    internal bool CommitHexText()
    {
        if (!ColorHex.TryParse(_hexBox.Text, out var color))
        {
            _errorText.Visibility = Visibility.Visible;
            return false;
        }

        ApplyUserColor(color);
        return true;
    }

    private void ApplyUserColor(Color color)
    {
        SelectedColor = color;
        ColorChanged?.Invoke(this, color);
    }

    private void RefreshUi()
    {
        _errorText.Visibility = Visibility.Collapsed;
        var hex = ColorHex.ToHex(_selectedColor);
        _hexBox.Text = hex;

        if (_previewButton is not null)
        {
            _previewButton.Background = CreateBrush(_selectedColor);
            _previewButton.ToolTip = hex;
        }
    }

    private void OnPreviewClick(object sender, RoutedEventArgs e) =>
        _picker?.Open(_selectedColor, (FrameworkElement)sender);

    private void OnPickerConfirmed(object? sender, Color color) => ApplyPickedColor(color);

    private void OnHexKeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Enter)
        {
            CommitHexText();
            e.Handled = true;
        }
        else if (e.Key == Key.Escape)
        {
            RefreshUi();
            e.Handled = true;
        }
    }

    private void OnHexLostKeyboardFocus(object sender, KeyboardFocusChangedEventArgs e) => CommitHexText();

    private static SolidColorBrush CreateBrush(Color color)
    {
        var brush = new SolidColorBrush(color);
        brush.Freeze();
        return brush;
    }
}
