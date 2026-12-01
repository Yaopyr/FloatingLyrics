using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;
using Button = System.Windows.Controls.Button;
using Color = System.Windows.Media.Color;
using KeyEventArgs = System.Windows.Input.KeyEventArgs;
using Point = System.Windows.Point;
using Size = System.Windows.Size;
using UserControl = System.Windows.Controls.UserControl;

namespace FloatingLyrics.App.Settings.Controls;

/// <summary>
/// Colour picker with twelve presets, a #RRGGBB field and a popup hosting the
/// in-app HSV picker. Dragging inside the popup only previews; the value is
/// committed after a short debounce, on close, or immediately for presets and
/// valid hex input. Invalid text is flagged with a red outline and a hint
/// instead of being committed, so the bound value always stays a valid colour.
/// </summary>
public partial class ColorSwatchPicker : UserControl
{
    private const int CommitDelayMilliseconds = 150;
    private const int OutsideClickGuardMilliseconds = 250;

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
    private readonly DispatcherTimer _commitTimer;
    private Color _pendingColor;
    private Color _openedColor;
    private CloseReason _closeReason = CloseReason.Outside;
    private DateTime _ignoreToggleUntil;

    public ColorSwatchPicker()
    {
        InitializeComponent();
        _commitTimer = new DispatcherTimer
        {
            Interval = TimeSpan.FromMilliseconds(CommitDelayMilliseconds),
        };
        _commitTimer.Tick += OnCommitTimerTick;
        PickerPopup.CustomPopupPlacementCallback = PlacePopup;
        IsEnabledChanged += OnIsEnabledChanged;
        BuildSwatches();
        SyncUi();
    }

    private enum CloseReason
    {
        /// <summary>Click outside the popup, window close or navigation.</summary>
        Outside,
        /// <summary>The preview button, "完成" or a preset.</summary>
        User,
        /// <summary>Escape; the colour from before opening is restored.</summary>
        Cancel,
        /// <summary>The control was disabled; pending input is discarded.</summary>
        Disabled,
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

            var button = new Button
            {
                Style = style,
                Background = CreateBrush(color),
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
            ApplyColor(color);

            // Clicking the already-selected swatch does not raise the DP change,
            // so refresh the text/error state explicitly after invalid input.
            HexInput.Text = ColorHex.ToHex(color);
        }
    }

    private void OnPreviewClick(object sender, RoutedEventArgs e)
    {
        // A StaysOpen=false popup closes on the same mouse press; ignore the
        // paired click so it does not immediately reopen.
        if (DateTime.UtcNow < _ignoreToggleUntil)
        {
            _ignoreToggleUntil = default;
            return;
        }

        if (!IsEnabled)
        {
            return;
        }

        if (PickerPopup.IsOpen)
        {
            ClosePopup(CloseReason.User);
        }
        else
        {
            OpenPopup();
        }
    }

    private void OpenPopup()
    {
        _openedColor = SelectedColor;
        _pendingColor = SelectedColor;
        HsvPicker.SetColor(SelectedColor);
        PopupHex.Text = ColorHex.ToHex(SelectedColor);
        PickerPopup.IsOpen = true;
    }

    /// <summary>
    /// Tries below the colour button first, then above it. WPF picks the
    /// placement with the most visible area, so the picker stays on screen
    /// when the colour row is near the bottom edge.
    /// </summary>
    private static CustomPopupPlacement[] PlacePopup(
        Size popupSize,
        Size targetSize,
        Point offset) =>
    [
        new CustomPopupPlacement(
            new Point(0, targetSize.Height + 6),
            PopupPrimaryAxis.Horizontal),
        new CustomPopupPlacement(
            new Point(0, -popupSize.Height - 6),
            PopupPrimaryAxis.Horizontal),
    ];

    private void OnPickerPopupOpened(object? sender, EventArgs e)
    {
        // Wait for the popup's visual tree so keyboard focus lands on the
        // saturation/value surface instead of the popup root.
        Dispatcher.BeginInvoke(
            new Action(HsvPicker.FocusColorSurface),
            DispatcherPriority.Input);
    }

    private void OnPickerPopupClosed(object? sender, EventArgs e)
    {
        var reason = _closeReason;
        _closeReason = CloseReason.Outside;
        _commitTimer.Stop();

        if (reason == CloseReason.Outside)
        {
            _ignoreToggleUntil = DateTime.UtcNow.AddMilliseconds(OutsideClickGuardMilliseconds);
        }

        if (reason == CloseReason.Cancel)
        {
            RestoreOpenedColor();
            return;
        }

        if (reason != CloseReason.Disabled)
        {
            CommitPending();
        }
    }

    private void OnDoneClick(object sender, RoutedEventArgs e) => ClosePopup(CloseReason.User);

    private void OnPickerKeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key != Key.Escape || !PickerPopup.IsOpen)
        {
            return;
        }

        ClosePopup(CloseReason.Cancel);
        e.Handled = true;
    }

    private void ClosePopup(CloseReason reason)
    {
        _closeReason = reason;
        _commitTimer.Stop();
        PickerPopup.IsOpen = false;
    }

    private void OnHsvColorPreviewed(object? sender, Color color)
    {
        _pendingColor = color;
        PreviewButton.Background = CreateBrush(color);

        var hex = ColorHex.ToHex(color);
        PopupHex.Text = hex;
        if (!HexInput.IsKeyboardFocusWithin)
        {
            HexInput.Text = hex;
        }

        _commitTimer.Stop();
        _commitTimer.Start();
    }

    private void OnCommitTimerTick(object? sender, EventArgs e)
    {
        _commitTimer.Stop();
        CommitPending();
    }

    private void CommitPending()
    {
        if (_pendingColor != SelectedColor)
        {
            SetCurrentValue(SelectedColorProperty, _pendingColor);
        }
    }

    private void RestoreOpenedColor()
    {
        _pendingColor = _openedColor;
        if (SelectedColor != _openedColor)
        {
            SetCurrentValue(SelectedColorProperty, _openedColor);
        }

        SyncUi();
    }

    private void OnIsEnabledChanged(object sender, DependencyPropertyChangedEventArgs e)
    {
        if (e.NewValue is false && PickerPopup is not null && PickerPopup.IsOpen)
        {
            ClosePopup(CloseReason.Disabled);
        }
    }

    private void SyncUi()
    {
        if (PreviewButton is null)
        {
            return;
        }

        var color = SelectedColor;
        PreviewButton.Background = CreateBrush(color);

        _pendingColor = color;
        _commitTimer.Stop();
        HsvPicker.SetColor(color);
        PopupHex.Text = ColorHex.ToHex(color);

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
            ApplyColor(color);
            HexInput.Text = ColorHex.ToHex(color);
        }
        else
        {
            // Invalid input never replaces the current colour; the typed text
            // stays visible so the user can fix it.
            SetCurrentValue(HasErrorProperty, true);
        }
    }

    /// <summary>Commits a colour coming from a preset or the hex field.</summary>
    private void ApplyColor(Color color)
    {
        _commitTimer.Stop();
        _pendingColor = color;
        SetCurrentValue(HasErrorProperty, false);
        SetCurrentValue(SelectedColorProperty, color);

        // The dependency property may already hold this value, in which case
        // SyncUi did not run; refresh the picker and hex display directly.
        HsvPicker.SetColor(color);
        PopupHex.Text = ColorHex.ToHex(color);
    }

    private static SolidColorBrush CreateBrush(Color color)
    {
        var brush = new SolidColorBrush(color);
        brush.Freeze();
        return brush;
    }
}
