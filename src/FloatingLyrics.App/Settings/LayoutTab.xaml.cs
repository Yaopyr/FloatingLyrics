using System.Windows;
using System.Windows.Controls;
using FloatingLyrics.App.Configuration;
using FloatingLyrics.App.Overlay;
using FloatingLyrics.Core.Config;
using CheckBox = System.Windows.Controls.CheckBox;
using UserControl = System.Windows.Controls.UserControl;

namespace FloatingLyrics.App.Settings;

/// <summary>
/// Layout settings. The monitor list is rebuilt from
/// <see cref="MonitorService"/>; an empty selection means "all monitors".
/// </summary>
public partial class LayoutTab : UserControl
{
    private readonly ConfigService _config;
    private readonly MonitorService _monitors;
    private readonly Action _onSaved;
    private bool _loading = true;
    private bool _applying;

    public LayoutTab(ConfigService config, MonitorService monitors, Action onSaved)
    {
        _config = config ?? throw new ArgumentNullException(nameof(config));
        _monitors = monitors ?? throw new ArgumentNullException(nameof(monitors));
        _onSaved = onSaved ?? throw new ArgumentNullException(nameof(onSaved));

        InitializeComponent();
        Loaded += OnLoaded;
        Unloaded += OnUnloaded;
        _loading = false;
    }

    private void OnLoaded(object sender, RoutedEventArgs e)
    {
        _config.Changed += OnConfigChanged;
        _monitors.Changed += OnMonitorsChanged;
        LoadFromConfig();
    }

    private void OnUnloaded(object sender, RoutedEventArgs e)
    {
        _config.Changed -= OnConfigChanged;
        _monitors.Changed -= OnMonitorsChanged;
    }

    private void OnConfigChanged(AppConfig config)
    {
        if (_loading || _applying)
        {
            return;
        }

        LoadFromConfig();
    }

    private void OnMonitorsChanged()
    {
        if (_loading)
        {
            return;
        }

        _loading = true;
        try
        {
            RebuildMonitors();
        }
        finally
        {
            _loading = false;
        }
    }

    private void LoadFromConfig()
    {
        var layout = _config.Current.Layout;

        _loading = true;
        try
        {
            MaxLinesSlider.Value = layout.MaxVisibleLines;
            MarginSlider.Value = layout.Margin;
            GapSlider.Value = layout.Gap;
            WidthRatioSlider.Value = layout.MaxWidthRatio;
            AvoidOverlapCheck.IsChecked = layout.AvoidOverlap;
            ShowTaskbarWidgetCheck.IsChecked = _config.Current.System.ShowTaskbarWidget;
            RebuildMonitors();
        }
        finally
        {
            _loading = false;
        }

        UpdateValueLabels();
    }

    private void RebuildMonitors()
    {
        MonitorPanel.Children.Clear();
        var monitors = _monitors.GetMonitors();
        if (monitors.Count == 0)
        {
            MonitorPanel.Children.Add(new TextBlock
            {
                Text = "未检测到显示器",
                Foreground = TryFindResource("BrushMuted") as System.Windows.Media.Brush
                    ?? System.Windows.Media.Brushes.Gray,
                FontSize = 12,
            });
            return;
        }

        var selected = _config.Current.Layout.Monitors;
        foreach (var monitor in monitors)
        {
            var label = $"{monitor.Id} · {monitor.WorkArea.Width:0}×{monitor.WorkArea.Height:0}";
            if (monitor.IsPrimary)
            {
                label += "（主显示器）";
            }

            var checkBox = new CheckBox
            {
                Content = label,
                Tag = monitor.Id,
                Margin = new Thickness(0, 0, 0, 6),
                Style = TryFindResource("DarkCheckBox") as Style,
                IsChecked = selected.Contains(monitor.Id, StringComparer.OrdinalIgnoreCase),
            };
            checkBox.Checked += OnMonitorChanged;
            checkBox.Unchecked += OnMonitorChanged;
            MonitorPanel.Children.Add(checkBox);
        }
    }

    private void ApplyFromControls()
    {
        if (_loading || _applying)
        {
            return;
        }

        var selectedMonitors = MonitorPanel.Children
            .OfType<CheckBox>()
            .Where(checkBox => checkBox.IsChecked == true && checkBox.Tag is string)
            .Select(checkBox => (string)checkBox.Tag)
            .ToList();

        _applying = true;
        try
        {
            _config.Update(config =>
            {
                var layout = config.Layout;
                layout.MaxVisibleLines = (int)Math.Round(MaxLinesSlider.Value);
                layout.Margin = MarginSlider.Value;
                layout.Gap = GapSlider.Value;
                layout.MaxWidthRatio = WidthRatioSlider.Value;
                layout.AvoidOverlap = AvoidOverlapCheck.IsChecked == true;
                layout.Monitors = selectedMonitors;
                config.System.ShowTaskbarWidget = ShowTaskbarWidgetCheck.IsChecked == true;
            });
        }
        finally
        {
            _applying = false;
        }

        UpdateValueLabels();
        _onSaved();
    }

    private void OnSliderChanged(object sender, RoutedPropertyChangedEventArgs<double> e)
    {
        if (_loading)
        {
            return;
        }

        ApplyFromControls();
    }

    private void OnControlChanged(object sender, RoutedEventArgs e)
    {
        if (_loading)
        {
            return;
        }

        ApplyFromControls();
    }

    private void OnMonitorChanged(object sender, RoutedEventArgs e)
    {
        if (_loading)
        {
            return;
        }

        ApplyFromControls();
    }

    private void UpdateValueLabels()
    {
        MaxLinesValue.Text = $"{MaxLinesSlider.Value:0} 句";
        MarginValue.Text = $"{MarginSlider.Value:0} px";
        GapValue.Text = $"{GapSlider.Value:0} px";
        WidthRatioValue.Text = $"{WidthRatioSlider.Value:P0}";
    }
}
