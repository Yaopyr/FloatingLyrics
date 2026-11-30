using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;

namespace FloatingLyrics.App.Settings.Controls;

/// <summary>
/// Collapsible card section. The header is a full-width toggle with a rotating
/// chevron, and the body is the inherited
/// <see cref="ContentControl.Content"/> property.
/// </summary>
public class Expander : ContentControl
{
    public static readonly DependencyProperty HeaderProperty = DependencyProperty.Register(
        nameof(Header),
        typeof(string),
        typeof(Expander),
        new PropertyMetadata(string.Empty, OnHeaderChanged));

    public static readonly DependencyProperty IsExpandedProperty = DependencyProperty.Register(
        nameof(IsExpanded),
        typeof(bool),
        typeof(Expander),
        new FrameworkPropertyMetadata(
            false,
            FrameworkPropertyMetadataOptions.BindsTwoWayByDefault));

    public static readonly DependencyProperty AccessibleNameProperty = DependencyProperty.Register(
        nameof(AccessibleName),
        typeof(string),
        typeof(Expander),
        new PropertyMetadata(string.Empty, OnAccessibleNameChanged));

    public string Header
    {
        get => (string)GetValue(HeaderProperty);
        set => SetValue(HeaderProperty, value);
    }

    public bool IsExpanded
    {
        get => (bool)GetValue(IsExpandedProperty);
        set => SetValue(IsExpandedProperty, value);
    }

    public string AccessibleName
    {
        get => (string)GetValue(AccessibleNameProperty);
        set => SetValue(AccessibleNameProperty, value);
    }

    private static void OnHeaderChanged(DependencyObject d, DependencyPropertyChangedEventArgs e) =>
        UpdateAutomationName((Expander)d);

    private static void OnAccessibleNameChanged(DependencyObject d, DependencyPropertyChangedEventArgs e) =>
        UpdateAutomationName((Expander)d);

    private static void UpdateAutomationName(Expander expander)
    {
        var name = string.IsNullOrWhiteSpace(expander.AccessibleName) ? expander.Header : expander.AccessibleName;
        AutomationProperties.SetName(expander, name);
    }
}
