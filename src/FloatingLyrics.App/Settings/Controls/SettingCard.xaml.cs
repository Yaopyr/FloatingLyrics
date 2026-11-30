using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;

namespace FloatingLyrics.App.Settings.Controls;

/// <summary>
/// Fluent card that groups settings under a header and an optional
/// description. The card body is the inherited <see cref="ContentControl.Content"/>
/// property, so pages can nest controls and name them normally.
/// </summary>
public class SettingCard : ContentControl
{
    public static readonly DependencyProperty HeaderProperty = DependencyProperty.Register(
        nameof(Header),
        typeof(string),
        typeof(SettingCard),
        new PropertyMetadata(string.Empty, OnHeaderChanged));

    public static readonly DependencyProperty DescriptionProperty = DependencyProperty.Register(
        nameof(Description),
        typeof(string),
        typeof(SettingCard),
        new PropertyMetadata(string.Empty));

    public static readonly DependencyProperty AccessibleNameProperty = DependencyProperty.Register(
        nameof(AccessibleName),
        typeof(string),
        typeof(SettingCard),
        new PropertyMetadata(string.Empty, OnAccessibleNameChanged));

    public string Header
    {
        get => (string)GetValue(HeaderProperty);
        set => SetValue(HeaderProperty, value);
    }

    public string Description
    {
        get => (string)GetValue(DescriptionProperty);
        set => SetValue(DescriptionProperty, value);
    }

    public string AccessibleName
    {
        get => (string)GetValue(AccessibleNameProperty);
        set => SetValue(AccessibleNameProperty, value);
    }

    private static void OnHeaderChanged(DependencyObject d, DependencyPropertyChangedEventArgs e) =>
        UpdateAutomationName((SettingCard)d);

    private static void OnAccessibleNameChanged(DependencyObject d, DependencyPropertyChangedEventArgs e) =>
        UpdateAutomationName((SettingCard)d);

    private static void UpdateAutomationName(SettingCard card)
    {
        // An explicit AccessibleName wins; otherwise the visible header is the
        // best screen-reader label.
        var name = string.IsNullOrWhiteSpace(card.AccessibleName) ? card.Header : card.AccessibleName;
        AutomationProperties.SetName(card, name);
    }
}
