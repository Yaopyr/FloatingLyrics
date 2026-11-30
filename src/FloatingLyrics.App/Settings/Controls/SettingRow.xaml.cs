using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;

namespace FloatingLyrics.App.Settings.Controls;

/// <summary>
/// Two-column setting row: label and optional hint on the left, control slot on
/// the right. Below <see cref="NarrowWidth"/> the slot moves under the label so
/// narrow hosts (cards, docked panels) stay readable. The slot is the inherited
/// <see cref="ContentControl.Content"/> property.
/// </summary>
public class SettingRow : ContentControl
{
    private const double NarrowWidth = 420;

    public static readonly DependencyProperty LabelProperty = DependencyProperty.Register(
        nameof(Label),
        typeof(string),
        typeof(SettingRow),
        new PropertyMetadata(string.Empty, OnLabelChanged));

    public static readonly DependencyProperty HintProperty = DependencyProperty.Register(
        nameof(Hint),
        typeof(string),
        typeof(SettingRow),
        new PropertyMetadata(string.Empty));

    public static readonly DependencyProperty AccessibleNameProperty = DependencyProperty.Register(
        nameof(AccessibleName),
        typeof(string),
        typeof(SettingRow),
        new PropertyMetadata(string.Empty, OnAccessibleNameChanged));

    private StackPanel? _labelPanel;
    private ContentPresenter? _host;
    private bool _narrow;

    public string Label
    {
        get => (string)GetValue(LabelProperty);
        set => SetValue(LabelProperty, value);
    }

    public string Hint
    {
        get => (string)GetValue(HintProperty);
        set => SetValue(HintProperty, value);
    }

    public string AccessibleName
    {
        get => (string)GetValue(AccessibleNameProperty);
        set => SetValue(AccessibleNameProperty, value);
    }

    public override void OnApplyTemplate()
    {
        base.OnApplyTemplate();
        _labelPanel = GetTemplateChild("PART_LabelPanel") as StackPanel;
        _host = GetTemplateChild("PART_Host") as ContentPresenter;
        _narrow = false;
        ApplyLayout(ActualWidth > 0 && ActualWidth < NarrowWidth);
    }

    protected override void OnRenderSizeChanged(SizeChangedInfo sizeInfo)
    {
        base.OnRenderSizeChanged(sizeInfo);
        ApplyLayout(ActualWidth > 0 && ActualWidth < NarrowWidth);
    }

    private static void OnLabelChanged(DependencyObject d, DependencyPropertyChangedEventArgs e) =>
        UpdateAutomationName((SettingRow)d);

    private static void OnAccessibleNameChanged(DependencyObject d, DependencyPropertyChangedEventArgs e) =>
        UpdateAutomationName((SettingRow)d);

    private static void UpdateAutomationName(SettingRow row)
    {
        var name = string.IsNullOrWhiteSpace(row.AccessibleName) ? row.Label : row.AccessibleName;
        AutomationProperties.SetName(row, name);
    }

    private void ApplyLayout(bool narrow)
    {
        if (_narrow == narrow || _host is null)
        {
            return;
        }

        _narrow = narrow;
        if (narrow)
        {
            Grid.SetRow(_host, 1);
            Grid.SetColumn(_host, 0);
            Grid.SetColumnSpan(_host, 2);
            _host.Margin = new Thickness(0, 8, 0, 0);
            if (_labelPanel is not null)
            {
                _labelPanel.Margin = new Thickness(0);
                _labelPanel.VerticalAlignment = VerticalAlignment.Top;
            }
        }
        else
        {
            Grid.SetRow(_host, 0);
            Grid.SetColumn(_host, 1);
            Grid.SetColumnSpan(_host, 1);
            _host.Margin = new Thickness(0);
            if (_labelPanel is not null)
            {
                _labelPanel.Margin = new Thickness(0, 0, 16, 0);
                _labelPanel.VerticalAlignment = VerticalAlignment.Center;
            }
        }
    }
}
