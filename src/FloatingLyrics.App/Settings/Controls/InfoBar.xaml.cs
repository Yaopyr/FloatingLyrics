using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using UserControl = System.Windows.Controls.UserControl;

namespace FloatingLyrics.App.Settings.Controls;

/// <summary>Severity of an <see cref="InfoBar"/>.</summary>
public enum InfoBarSeverity
{
    Informational,
    Warning,
}

/// <summary>
/// Inline message strip with an icon, a title/message pair and a close button.
/// <see cref="IsOpen"/> collapses the bar without destroying the instance.
/// </summary>
public partial class InfoBar : UserControl
{
    public static readonly DependencyProperty SeverityProperty = DependencyProperty.Register(
        nameof(Severity),
        typeof(InfoBarSeverity),
        typeof(InfoBar),
        new PropertyMetadata(InfoBarSeverity.Informational));

    public static readonly DependencyProperty TitleProperty = DependencyProperty.Register(
        nameof(Title),
        typeof(string),
        typeof(InfoBar),
        new PropertyMetadata(string.Empty, OnTitleChanged));

    public static readonly DependencyProperty MessageProperty = DependencyProperty.Register(
        nameof(Message),
        typeof(string),
        typeof(InfoBar),
        new PropertyMetadata(string.Empty, OnMessageChanged));

    public static readonly DependencyProperty IsOpenProperty = DependencyProperty.Register(
        nameof(IsOpen),
        typeof(bool),
        typeof(InfoBar),
        new FrameworkPropertyMetadata(
            true,
            FrameworkPropertyMetadataOptions.BindsTwoWayByDefault,
            OnIsOpenChanged));

    public static readonly DependencyProperty AccessibleNameProperty = DependencyProperty.Register(
        nameof(AccessibleName),
        typeof(string),
        typeof(InfoBar),
        new PropertyMetadata(string.Empty, OnAccessibleNameChanged));

    public InfoBar()
    {
        InitializeComponent();
        ApplyIsOpen();
        UpdateTextVisibility();
        UpdateAutomationName();
    }

    public InfoBarSeverity Severity
    {
        get => (InfoBarSeverity)GetValue(SeverityProperty);
        set => SetValue(SeverityProperty, value);
    }

    public string Title
    {
        get => (string)GetValue(TitleProperty);
        set => SetValue(TitleProperty, value);
    }

    public string Message
    {
        get => (string)GetValue(MessageProperty);
        set => SetValue(MessageProperty, value);
    }

    public bool IsOpen
    {
        get => (bool)GetValue(IsOpenProperty);
        set => SetValue(IsOpenProperty, value);
    }

    public string AccessibleName
    {
        get => (string)GetValue(AccessibleNameProperty);
        set => SetValue(AccessibleNameProperty, value);
    }

    private static void OnTitleChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        ((InfoBar)d).UpdateTextVisibility();
        ((InfoBar)d).UpdateAutomationName();
    }

    private static void OnMessageChanged(DependencyObject d, DependencyPropertyChangedEventArgs e) =>
        ((InfoBar)d).UpdateTextVisibility();

    private static void OnIsOpenChanged(DependencyObject d, DependencyPropertyChangedEventArgs e) =>
        ((InfoBar)d).ApplyIsOpen();

    private static void OnAccessibleNameChanged(DependencyObject d, DependencyPropertyChangedEventArgs e) =>
        ((InfoBar)d).UpdateAutomationName();

    private void UpdateAutomationName()
    {
        var name = string.IsNullOrWhiteSpace(AccessibleName) ? Title : AccessibleName;
        AutomationProperties.SetName(this, name);
    }

    private void UpdateTextVisibility()
    {
        if (TitleText is not null)
        {
            TitleText.Visibility = string.IsNullOrWhiteSpace(Title) ? Visibility.Collapsed : Visibility.Visible;
        }

        if (MessageText is not null)
        {
            MessageText.Visibility = string.IsNullOrWhiteSpace(Message) ? Visibility.Collapsed : Visibility.Visible;
        }
    }

    private void ApplyIsOpen()
    {
        Visibility = IsOpen ? Visibility.Visible : Visibility.Collapsed;
    }

    private void OnCloseClick(object sender, RoutedEventArgs e) =>
        SetCurrentValue(IsOpenProperty, false);
}
