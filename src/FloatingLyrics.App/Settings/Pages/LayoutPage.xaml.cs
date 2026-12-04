using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using FloatingLyrics.App.Configuration;
using FloatingLyrics.App.Overlay;
using FloatingLyrics.App.Settings.Controls;
using FloatingLyrics.Core.Config;
using NumberBox = Wpf.Ui.Controls.NumberBox;
using ToggleSwitch = Wpf.Ui.Controls.ToggleSwitch;

namespace FloatingLyrics.App.Settings.Pages;

/// <summary>
/// Layout settings. The monitor list is rebuilt from
/// <see cref="MonitorService"/>; an empty selection means "all monitors".
/// </summary>
public partial class LayoutPage : SettingsPageBase
{
    private readonly MonitorService _monitors;
    private readonly List<ToggleSwitch> _monitorSwitches = [];
    private bool _loading = true;
    private bool _applying;
    private LayoutSnapshot _snapshot;

    public LayoutPage(ConfigService config, MonitorService monitors, Action<string, bool> notify)
        : base(config, notify)
    {
        _monitors = monitors ?? throw new ArgumentNullException(nameof(monitors));

        InitializeComponent();

        NumericField.Wire(MaxLinesSlider, MaxLinesBox);
        MaxLinesBox.ValueChanged += (_, _) =>
            OnNumericChanged(MaxLinesBox, Config.Current.Layout.MaxVisibleLines);
        NumericField.Wire(MarginSlider, MarginBox);
        MarginBox.ValueChanged += (_, _) =>
            OnNumericChanged(MarginBox, Config.Current.Layout.Margin);
        NumericField.Wire(GapSlider, GapBox);
        GapBox.ValueChanged += (_, _) =>
            OnNumericChanged(GapBox, Config.Current.Layout.Gap);
        NumericField.Wire(WidthRatioSlider, WidthRatioBox);
        WidthRatioBox.ValueChanged += (_, _) =>
            OnNumericChanged(WidthRatioBox, Config.Current.Layout.MaxWidthRatio * 100.0);

        AvoidOverlapSwitch.Checked += OnToggleChanged;
        AvoidOverlapSwitch.Unchecked += OnToggleChanged;
        ShowTaskbarWidgetSwitch.Checked += OnToggleChanged;
        ShowTaskbarWidgetSwitch.Unchecked += OnToggleChanged;

        Loaded += OnLoaded;
        Unloaded += OnUnloaded;
        _loading = false;
    }

    protected override string SectionTitle => "布局";

    protected override void ResetScope(AppConfig config) =>
        SettingsResetScopes.ResetLayout(config);

    protected override void ReloadFromConfig() => LoadFromConfig();

    private async void OnResetPageClick(object sender, RoutedEventArgs e) => await ResetPageAsync();

    private void OnLoaded(object sender, RoutedEventArgs e)
    {
        Config.Changed += OnConfigChanged;
        _monitors.Changed += OnMonitorsChanged;
        LoadFromConfig();
    }

    private void OnUnloaded(object sender, RoutedEventArgs e)
    {
        Config.Changed -= OnConfigChanged;
        _monitors.Changed -= OnMonitorsChanged;
    }

    private void OnConfigChanged(AppConfig config)
    {
        if (_loading || _applying)
        {
            return;
        }

        // Other pages raise the same event for their own sliders. Rebuilding
        // here would recreate the monitor toggles and steal focus, so only
        // react when a setting this page owns actually changed.
        if (CaptureSnapshot().Equals(_snapshot))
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
        var layout = Config.Current.Layout;

        _loading = true;
        try
        {
            MaxLinesBox.Value = layout.MaxVisibleLines;
            MaxLinesSlider.Value = layout.MaxVisibleLines;
            MarginBox.Value = layout.Margin;
            MarginSlider.Value = layout.Margin;
            GapBox.Value = layout.Gap;
            GapSlider.Value = layout.Gap;
            WidthRatioBox.Value = layout.MaxWidthRatio * 100.0;
            WidthRatioSlider.Value = layout.MaxWidthRatio * 100.0;
            AvoidOverlapSwitch.IsChecked = layout.AvoidOverlap;
            ShowTaskbarWidgetSwitch.IsChecked = Config.Current.System.ShowTaskbarWidget;
            RebuildMonitors();
            _snapshot = CaptureSnapshot();
        }
        finally
        {
            _loading = false;
        }
    }

    private LayoutSnapshot CaptureSnapshot()
    {
        var layout = Config.Current.Layout;
        return new LayoutSnapshot(
            layout.MaxVisibleLines,
            layout.Margin,
            layout.Gap,
            layout.MaxWidthRatio,
            layout.AvoidOverlap,
            string.Join('\u001F', layout.Monitors),
            Config.Current.System.ShowTaskbarWidget);
    }

    private void RebuildMonitors()
    {
        MonitorPanel.Children.Clear();
        _monitorSwitches.Clear();

        var monitors = _monitors.GetMonitors();
        if (monitors.Count == 0)
        {
            var emptyHint = new TextBlock
            {
                Text = "未检测到显示器",
                FontSize = 12,
            };
            emptyHint.SetResourceReference(
                TextBlock.ForegroundProperty, "TextFillColorSecondaryBrush");
            MonitorPanel.Children.Add(emptyHint);
            return;
        }

        var selected = Config.Current.Layout.Monitors;
        foreach (var monitor in monitors)
        {
            var label = $"{monitor.Id} · {monitor.WorkArea.Width:0}×{monitor.WorkArea.Height:0}";
            if (monitor.IsPrimary)
            {
                label += "（主显示器）";
            }

            var toggle = new ToggleSwitch
            {
                Tag = monitor.Id,
                IsChecked = selected.Contains(monitor.Id, StringComparer.OrdinalIgnoreCase),
                VerticalAlignment = VerticalAlignment.Center,
            };
            AutomationProperties.SetName(toggle, label);
            toggle.Checked += OnToggleChanged;
            toggle.Unchecked += OnToggleChanged;
            _monitorSwitches.Add(toggle);

            // The monitor label can be long ("\\\\.\\DISPLAY1 · 2560×1440");
            // a CardControl would clip it inside its fixed label column.
            var row = new Grid
            {
                Margin = new Thickness(0, 0, 0, 8),
            };
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            row.ColumnDefinitions.Add(new ColumnDefinition
            {
                Width = new GridLength(1, GridUnitType.Star),
            });
            row.Children.Add(toggle);

            var labelText = new TextBlock
            {
                Text = label,
                Margin = new Thickness(10, 0, 0, 0),
                VerticalAlignment = VerticalAlignment.Center,
                FontSize = 13,
                TextWrapping = TextWrapping.Wrap,
            };
            labelText.SetResourceReference(
                TextBlock.ForegroundProperty, "TextFillColorPrimaryBrush");
            Grid.SetColumn(labelText, 1);
            row.Children.Add(labelText);
            MonitorPanel.Children.Add(row);
        }
    }

    private void ApplyFromControls()
    {
        if (_loading || _applying)
        {
            return;
        }

        var selectedMonitors = _monitorSwitches
            .Where(toggle => toggle.IsChecked == true && toggle.Tag is string)
            .Select(toggle => (string)toggle.Tag)
            .ToList();

        _applying = true;
        try
        {
            Config.Update(config =>
            {
                var layout = config.Layout;
                layout.MaxVisibleLines =
                    (int)Math.Round(MaxLinesBox.Value ?? config.Layout.MaxVisibleLines);
                layout.Margin = MarginBox.Value ?? config.Layout.Margin;
                layout.Gap = GapBox.Value ?? config.Layout.Gap;
                layout.MaxWidthRatio =
                    (WidthRatioBox.Value ?? config.Layout.MaxWidthRatio * 100.0) / 100.0;
                layout.AvoidOverlap = AvoidOverlapSwitch.IsChecked == true;
                layout.Monitors = selectedMonitors;
                config.System.ShowTaskbarWidget = ShowTaskbarWidgetSwitch.IsChecked == true;
            });
        }
        finally
        {
            _applying = false;
        }

        // This page's own write must not look like an external layout change.
        _snapshot = CaptureSnapshot();
    }

    private void OnNumericChanged(NumberBox box, double currentValue)
    {
        if (_loading || _applying)
        {
            return;
        }

        if (box.Value is null)
        {
            // An empty box must restore the stored value instead of writing the
            // range minimum.
            _loading = true;
            try
            {
                box.Value = currentValue;
            }
            finally
            {
                _loading = false;
            }

            return;
        }

        ApplyFromControls();
    }

    private void OnToggleChanged(object sender, RoutedEventArgs e)
    {
        if (_loading)
        {
            return;
        }

        ApplyFromControls();
    }

    /// <summary>Value snapshot of the fields this page owns, for change scoping.</summary>
    private readonly record struct LayoutSnapshot(
        int MaxVisibleLines,
        double Margin,
        double Gap,
        double MaxWidthRatio,
        bool AvoidOverlap,
        string Monitors,
        bool TaskbarWidget);
}
