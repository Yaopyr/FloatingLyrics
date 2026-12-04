using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using FloatingLyrics.App.Configuration;
using FloatingLyrics.App.Overlay;
using FloatingLyrics.App.Settings.Controls;
using FloatingLyrics.Core.Config;
using Brush = System.Windows.Media.Brush;
using Brushes = System.Windows.Media.Brushes;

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
            MaxLinesRow.Value = layout.MaxVisibleLines;
            MarginRow.Value = layout.Margin;
            GapRow.Value = layout.Gap;
            WidthRatioRow.Value = layout.MaxWidthRatio * 100.0;
            AvoidOverlapSwitch.IsOn = layout.AvoidOverlap;
            ShowTaskbarWidgetSwitch.IsOn = Config.Current.System.ShowTaskbarWidget;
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
            MonitorPanel.Children.Add(new TextBlock
            {
                Text = "未检测到显示器",
                Foreground = TryFindResource("BrushMuted") as Brush ?? Brushes.Gray,
                FontSize = 12,
            });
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
                AccessibleName = label,
                IsOn = selected.Contains(monitor.Id, StringComparer.OrdinalIgnoreCase),
                VerticalAlignment = VerticalAlignment.Center,
            };
            toggle.IsOnChanged += OnMonitorChanged;
            _monitorSwitches.Add(toggle);

            // The monitor label can be long ("\\\\.\\DISPLAY1 · 2560×1440");
            // a SettingRow would clip it inside its fixed label column.
            var row = new StackPanel
            {
                Orientation = System.Windows.Controls.Orientation.Horizontal,
                Margin = new Thickness(0, 0, 0, 8),
            };
            row.Children.Add(toggle);
            row.Children.Add(new TextBlock
            {
                Text = label,
                Margin = new Thickness(10, 0, 0, 0),
                VerticalAlignment = VerticalAlignment.Center,
                Foreground = TryFindResource("BrushText") as Brush ?? Brushes.White,
                FontSize = 13,
                TextWrapping = TextWrapping.Wrap,
            });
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
            .Where(toggle => toggle.IsOn && toggle.Tag is string)
            .Select(toggle => (string)toggle.Tag)
            .ToList();

        _applying = true;
        try
        {
            Config.Update(config =>
            {
                var layout = config.Layout;
                layout.MaxVisibleLines = (int)Math.Round(MaxLinesRow.Value);
                layout.Margin = MarginRow.Value;
                layout.Gap = GapRow.Value;
                layout.MaxWidthRatio = WidthRatioRow.Value / 100.0;
                layout.AvoidOverlap = AvoidOverlapSwitch.IsOn;
                layout.Monitors = selectedMonitors;
                config.System.ShowTaskbarWidget = ShowTaskbarWidgetSwitch.IsOn;
            });
        }
        finally
        {
            _applying = false;
        }

        // This page's own write must not look like an external layout change.
        _snapshot = CaptureSnapshot();
    }

    private void OnSliderChanged(object sender, double e)
    {
        if (_loading)
        {
            return;
        }

        ApplyFromControls();
    }

    private void OnToggleChanged(object sender, RoutedPropertyChangedEventArgs<bool> e)
    {
        if (_loading)
        {
            return;
        }

        ApplyFromControls();
    }

    private void OnMonitorChanged(object sender, RoutedPropertyChangedEventArgs<bool> e)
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
