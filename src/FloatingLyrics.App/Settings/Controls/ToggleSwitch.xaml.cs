using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using MouseEventArgs = System.Windows.Input.MouseEventArgs;
using KeyEventArgs = System.Windows.Input.KeyEventArgs;

namespace FloatingLyrics.App.Settings.Controls;

/// <summary>
/// Fluent pill switch built on <see cref="ToggleButton"/>. <see cref="IsOn"/>
/// mirrors <see cref="ToggleButton.IsChecked"/> and a bubbling
/// <see cref="IsOnChanged"/> routed event reports each real change once.
/// Pressing inside and releasing outside the control does not toggle.
/// </summary>
public class ToggleSwitch : ToggleButton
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

    private bool _syncing;
    private bool _pressed;
    private bool _suppressClick;

    public ToggleSwitch()
    {
        // Seed IsChecked from IsOn so UI Automation reports Off, not
        // Indeterminate, before the first toggle.
        SetCurrentValue(IsCheckedProperty, IsOn);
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
        var value = (bool)e.NewValue;

        if (!control._syncing)
        {
            control._syncing = true;
            try
            {
                control.SetCurrentValue(IsCheckedProperty, value);
            }
            finally
            {
                control._syncing = false;
            }
        }

        control.RaiseEvent(new RoutedPropertyChangedEventArgs<bool>(
            (bool)e.OldValue,
            value,
            IsOnChangedEvent));
    }

    private static void OnAccessibleNameChanged(DependencyObject d, DependencyPropertyChangedEventArgs e) =>
        AutomationProperties.SetName(d, e.NewValue as string ?? string.Empty);

    protected override void OnChecked(RoutedEventArgs e)
    {
        base.OnChecked(e);
        SyncIsOnFromChecked();
    }

    protected override void OnUnchecked(RoutedEventArgs e)
    {
        base.OnUnchecked(e);
        SyncIsOnFromChecked();
    }

    /// <summary>
    /// Mirrors a click/keyboard toggle back into <see cref="IsOn"/> so the
    /// routed event fires once; programmatic IsOn changes are already syncing.
    /// </summary>
    private void SyncIsOnFromChecked()
    {
        if (_syncing)
        {
            return;
        }

        var value = IsChecked == true;
        if (IsOn == value)
        {
            return;
        }

        _syncing = true;
        try
        {
            SetCurrentValue(IsOnProperty, value);
        }
        finally
        {
            _syncing = false;
        }
    }

    protected override void OnMouseLeftButtonDown(MouseButtonEventArgs e)
    {
        _pressed = true;
        base.OnMouseLeftButtonDown(e);
    }

    protected override void OnMouseLeftButtonUp(MouseButtonEventArgs e)
    {
        _suppressClick = !_pressed || !IsMouseOver;
        _pressed = false;
        try
        {
            base.OnMouseLeftButtonUp(e);
        }
        finally
        {
            _suppressClick = false;
        }
    }

    protected override void OnLostMouseCapture(MouseEventArgs e)
    {
        _pressed = false;
        base.OnLostMouseCapture(e);
    }

    protected override void OnKeyDown(KeyEventArgs e)
    {
        if (e.Key == Key.Enter)
        {
            OnClick();
            e.Handled = true;
            return;
        }

        base.OnKeyDown(e);
    }

    protected override void OnClick()
    {
        if (_suppressClick)
        {
            return;
        }

        base.OnClick();
    }
}
