using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using Color = System.Windows.Media.Color;
using KeyEventArgs = System.Windows.Input.KeyEventArgs;
using MouseEventArgs = System.Windows.Input.MouseEventArgs;
using Point = System.Windows.Point;
using UserControl = System.Windows.Controls.UserControl;

namespace FloatingLyrics.App.Settings.Controls;

/// <summary>
/// Fluent-looking HSV picker: a saturation/value surface whose base colour
/// follows the hue slider. Every change raises <see cref="ColorPreviewed"/> so
/// the host can preview live; <see cref="SetColor"/> only refreshes the
/// control and never raises the event, which keeps external colour reloads
/// from feeding back into the host.
/// </summary>
public partial class HsvColorPicker : UserControl
{
    private const double SurfaceWidth = 218;
    private const double SurfaceHeight = 138;
    private const double MarkerSize = 12;
    private const double MarkerRadius = MarkerSize / 2;
    private const double KeyboardStep = 0.01;

    private HsvColor _hsv = new(0, 1, 1);
    private bool _updatingUi;

    public HsvColorPicker()
    {
        InitializeComponent();
        ApplyHsv(raiseEvent: false);
    }

    public event EventHandler<Color>? ColorPreviewed;

    public Color CurrentColor => ColorHsv.ToRgb(_hsv);

    /// <summary>Updates the picker from an external colour without notifying.</summary>
    public void SetColor(Color color)
    {
        _hsv = ColorHsv.FromRgb(color);
        ApplyHsv(raiseEvent: false);
    }

    /// <summary>Moves keyboard focus to the saturation/value surface.</summary>
    public void FocusColorSurface() => SvSurface.Focus();

    private void ApplyHsv(bool raiseEvent)
    {
        _updatingUi = true;
        try
        {
            var hueBrush = new SolidColorBrush(ColorHsv.ToRgb(_hsv.Hue, 1, 1));
            hueBrush.Freeze();
            HueBase.Background = hueBrush;

            if (Math.Abs(HueSlider.Value - _hsv.Hue) > 1e-9)
            {
                HueSlider.Value = _hsv.Hue;
            }

            UpdateMarker();
            UpdatePreview();
        }
        finally
        {
            _updatingUi = false;
        }

        if (raiseEvent)
        {
            ColorPreviewed?.Invoke(this, CurrentColor);
        }
    }

    private void UpdateMarker()
    {
        var x = Math.Clamp(_hsv.Saturation * SurfaceWidth - MarkerRadius, 0, SurfaceWidth - MarkerSize);
        var y = Math.Clamp((1 - _hsv.Value) * SurfaceHeight - MarkerRadius, 0, SurfaceHeight - MarkerSize);
        Canvas.SetLeft(SvMarker, x);
        Canvas.SetTop(SvMarker, y);
    }

    private void UpdatePreview()
    {
        var brush = new SolidColorBrush(CurrentColor);
        brush.Freeze();
        Preview.Background = brush;
    }

    private void OnSurfaceMouseDown(object sender, MouseButtonEventArgs e)
    {
        if (e.ChangedButton != MouseButton.Left)
        {
            return;
        }

        SvSurface.Focus();
        SvSurface.CaptureMouse();
        UpdateFromPoint(e.GetPosition(SvSurface));
        e.Handled = true;
    }

    private void OnSurfaceMouseMove(object sender, MouseEventArgs e)
    {
        if (!SvSurface.IsMouseCaptured || e.LeftButton != MouseButtonState.Pressed)
        {
            return;
        }

        UpdateFromPoint(e.GetPosition(SvSurface));
    }

    private void OnSurfaceMouseUp(object sender, MouseButtonEventArgs e)
    {
        if (e.ChangedButton != MouseButton.Left || !SvSurface.IsMouseCaptured)
        {
            return;
        }

        SvSurface.ReleaseMouseCapture();
        e.Handled = true;
    }

    private void UpdateFromPoint(Point point)
    {
        var saturation = Math.Clamp(point.X / SurfaceWidth, 0, 1);
        var value = Math.Clamp(1 - point.Y / SurfaceHeight, 0, 1);
        _hsv = _hsv with { Saturation = saturation, Value = value };
        ApplyHsv(raiseEvent: true);
    }

    private void OnSurfaceKeyDown(object sender, KeyEventArgs e)
    {
        var saturation = _hsv.Saturation;
        var value = _hsv.Value;

        switch (e.Key)
        {
            case Key.Left:
                saturation -= KeyboardStep;
                break;
            case Key.Right:
                saturation += KeyboardStep;
                break;
            case Key.Up:
                value += KeyboardStep;
                break;
            case Key.Down:
                value -= KeyboardStep;
                break;
            default:
                return;
        }

        _hsv = _hsv with
        {
            Saturation = Math.Clamp(saturation, 0, 1),
            Value = Math.Clamp(value, 0, 1),
        };
        ApplyHsv(raiseEvent: true);
        e.Handled = true;
    }

    private void OnHueChanged(object sender, RoutedPropertyChangedEventArgs<double> e)
    {
        if (_updatingUi)
        {
            return;
        }

        _hsv = _hsv with { Hue = e.NewValue };
        ApplyHsv(raiseEvent: true);
    }
}
