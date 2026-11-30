using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;
using KeyEventArgs = System.Windows.Input.KeyEventArgs;
using UserControl = System.Windows.Controls.UserControl;

namespace FloatingLyrics.App.Settings.Controls;

/// <summary>
/// Fluent pill switch. Exposes a two-way <see cref="IsOn"/> property and a
/// bubbling <see cref="IsOnChanged"/> routed event. Space or Enter toggles the
/// switch while it holds keyboard focus.
/// </summary>
public partial class ToggleSwitch : UserControl
{
    public static readonly DependencyProperty IsOnProperty = DependencyProperty.Register(
        nameof(IsOn),
        typeof(bool),
        typeof(ToggleSwitch),
        new FrameworkPropertyMetadata(
            false,
            FrameworkPropertyMetadataOptions.BindsTwoWayByDefault,
            OnIsOnPropertyChanged));

    public static readonly RoutedEvent IsOnChangedEvent = EventManager.RegisterRoutedEvent(
        nameof(IsOnChanged),
        RoutingStrategy.Bubble,
        typeof(RoutedPropertyChangedEventHandler<bool>),
        typeof(ToggleSwitch));

    public static readonly DependencyProperty AccessibleNameProperty = DependencyProperty.Register(
        nameof(AccessibleName),
        typeof(string),
        typeof(ToggleSwitch),
        new PropertyMetadata(string.Empty, OnAccessibleNameChanged));

    public ToggleSwitch()
    {
        InitializeComponent();
    }

    public event RoutedPropertyChangedEventHandler<bool> IsOnChanged
    {
        add => AddHandler(IsOnChangedEvent, value);
        remove => RemoveHandler(IsOnChangedEvent, value);
    }

    public bool IsOn
    {
        get => (bool)GetValue(IsOnProperty);
        set => SetValue(IsOnProperty, value);
    }

    public string AccessibleName
    {
        get => (string)GetValue(AccessibleNameProperty);
        set => SetValue(AccessibleNameProperty, value);
    }

    private static void OnIsOnPropertyChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        var control = (ToggleSwitch)d;
        control.RaiseEvent(new RoutedPropertyChangedEventArgs<bool>(
            (bool)e.OldValue,
            (bool)e.NewValue,
            IsOnChangedEvent));
    }

    private static void OnAccessibleNameChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        AutomationProperties.SetName(d, e.NewValue as string ?? string.Empty);
    }

    private void OnMouseLeftButtonDown(object sender, MouseButtonEventArgs e)
    {
        Focus();
        e.Handled = true;
    }

    private void OnMouseLeftButtonUp(object sender, MouseButtonEventArgs e)
    {
        Toggle();
        e.Handled = true;
    }

    private void OnKeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key is Key.Space or Key.Enter)
        {
            Toggle();
            e.Handled = true;
        }
    }

    private void Toggle()
    {
        if (IsEnabled)
        {
            // SetCurrentValue keeps a consumer binding intact.
            SetCurrentValue(IsOnProperty, !IsOn);
        }
    }
}
