using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using UserControl = System.Windows.Controls.UserControl;

namespace FloatingLyrics.App.Settings.Controls;

/// <summary>
/// Combo box bound to labelled values. <see cref="Items"/> carries the display
/// label and the strongly typed value, while <see cref="SelectedValue"/> exposes
/// the selected value directly so settings pages never need wrapper types.
/// </summary>
public partial class ComboBoxRow : UserControl
{
    public static readonly DependencyProperty ItemsProperty = DependencyProperty.Register(
        nameof(Items),
        typeof(IReadOnlyList<(string Label, object Value)>),
        typeof(ComboBoxRow),
        new PropertyMetadata(null, OnItemsChanged));

    public static readonly DependencyProperty SelectedValueProperty = DependencyProperty.Register(
        nameof(SelectedValue),
        typeof(object),
        typeof(ComboBoxRow),
        new FrameworkPropertyMetadata(
            null,
            FrameworkPropertyMetadataOptions.BindsTwoWayByDefault,
            OnSelectedValueChanged));

    public static readonly DependencyProperty AccessibleNameProperty = DependencyProperty.Register(
        nameof(AccessibleName),
        typeof(string),
        typeof(ComboBoxRow),
        new PropertyMetadata(string.Empty, OnAccessibleNameChanged));

    private readonly List<Option> _options = [];
    private bool _suppress;

    public ComboBoxRow()
    {
        InitializeComponent();
    }

    public event EventHandler<object?>? SelectionChanged;

    public IReadOnlyList<(string Label, object Value)>? Items
    {
        get => (IReadOnlyList<(string Label, object Value)>?)GetValue(ItemsProperty);
        set => SetValue(ItemsProperty, value);
    }

    public object? SelectedValue
    {
        get => GetValue(SelectedValueProperty);
        set => SetValue(SelectedValueProperty, value);
    }

    public string AccessibleName
    {
        get => (string)GetValue(AccessibleNameProperty);
        set => SetValue(AccessibleNameProperty, value);
    }

    private static void OnItemsChanged(DependencyObject d, DependencyPropertyChangedEventArgs e) =>
        ((ComboBoxRow)d).RebuildOptions();

    private static void OnSelectedValueChanged(DependencyObject d, DependencyPropertyChangedEventArgs e) =>
        ((ComboBoxRow)d).SelectValue();

    private static void OnAccessibleNameChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        var name = e.NewValue as string ?? string.Empty;
        AutomationProperties.SetName(d, name);
        if (d is ComboBoxRow { Combo: not null } row)
        {
            AutomationProperties.SetName(row.Combo, name);
        }
    }

    private void RebuildOptions()
    {
        _options.Clear();
        if (Items is not null)
        {
            foreach (var (label, value) in Items)
            {
                _options.Add(new Option(label, value));
            }
        }

        _suppress = true;
        try
        {
            Combo.ItemsSource = null;
            Combo.ItemsSource = _options;
            Combo.SelectedItem = _options.FirstOrDefault(option => Equals(option.Value, SelectedValue));
        }
        finally
        {
            _suppress = false;
        }
    }

    private void SelectValue()
    {
        if (_suppress || Combo is null)
        {
            return;
        }

        _suppress = true;
        try
        {
            Combo.SelectedItem = _options.FirstOrDefault(option => Equals(option.Value, SelectedValue));
        }
        finally
        {
            _suppress = false;
        }
    }

    private void OnComboSelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_suppress)
        {
            return;
        }

        var value = (Combo.SelectedItem as Option)?.Value;
        SetCurrentValue(SelectedValueProperty, value);
        SelectionChanged?.Invoke(this, value);
    }

    private sealed record Option(string Label, object Value);
}
