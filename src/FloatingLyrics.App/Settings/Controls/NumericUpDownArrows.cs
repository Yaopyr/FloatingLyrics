using System.Reflection;
using System.Windows;
using NumericUpDown = HandyControl.Controls.NumericUpDown;

namespace FloatingLyrics.App.Settings.Controls;

/// <summary>
/// Hides the up/down arrows of HandyControl's <see cref="NumericUpDown"/>.
/// HandyControls 3.5.2 exposes that switch only as an internal dependency
/// property, so the App-level implicit style sets this attached flag and the
/// callback drives the same property the control template binds to.
/// </summary>
public static class NumericUpDownArrows
{
    public static readonly DependencyProperty HideProperty = DependencyProperty.RegisterAttached(
        "Hide",
        typeof(bool),
        typeof(NumericUpDownArrows),
        new PropertyMetadata(false, OnHideChanged));

    private static readonly DependencyProperty ShowUpDownButtonProperty =
        (DependencyProperty?)typeof(NumericUpDown)
            .GetField("ShowUpDownButtonProperty", BindingFlags.Static | BindingFlags.NonPublic)
            ?.GetValue(null)
        ?? throw new InvalidOperationException(
            "HandyControl NumericUpDown.ShowUpDownButtonProperty was not found; the package version changed.");

    public static void SetHide(DependencyObject element, bool value) => element.SetValue(HideProperty, value);

    public static bool GetHide(DependencyObject element) => (bool)element.GetValue(HideProperty);

    private static void OnHideChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        if (d is NumericUpDown box && e.NewValue is true)
        {
            box.SetValue(ShowUpDownButtonProperty, false);
        }
    }
}
