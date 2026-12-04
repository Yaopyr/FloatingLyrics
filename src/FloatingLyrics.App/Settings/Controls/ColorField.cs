using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using Wpf.Ui.Controls;
using Button = Wpf.Ui.Controls.Button;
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
/// shows the error row without changing the current colour.
/// </summary>
internal sealed class ColorField
{
    private readonly TextBox _hexBox;
    private readonly TextBlock _errorText;
    private Color _selectedColor = Colors.White;

    public ColorField(TextBox hexBox, Panel swatchPanel, TextBlock errorText)
    {
        _hexBox = hexBox;
        _errorText = errorText;

        hexBox.KeyDown += OnHexKeyDown;
        hexBox.LostKeyboardFocus += OnHexLostKeyboardFocus;

        swatchPanel.Children.Clear();
        foreach (var hex in Presets)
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
                Appearance = ControlAppearance.Transparent,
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

    internal static IReadOnlyList<string> Presets { get; } =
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
        _hexBox.Text = ColorHex.ToHex(_selectedColor);
    }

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
