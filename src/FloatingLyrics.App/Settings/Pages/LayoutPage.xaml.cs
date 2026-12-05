using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using FloatingLyrics.App.Configuration;
using FloatingLyrics.App.Overlay;
using FloatingLyrics.App.Settings.Controls;
using FloatingLyrics.Core.Config;
using CheckBox = System.Windows.Controls.CheckBox;
using NumberBox = Wpf.Ui.Controls.NumberBox;

namespace FloatingLyrics.App.Settings.Pages;

/// <summary>
/// Layout settings with an explicit all-monitors/selected-monitors choice.
/// The stored empty monitor list still means all monitors, but that implicit
/// configuration detail is no longer exposed as an unexplained empty checklist.
/// </summary>
public partial class LayoutPage : SettingsPageBase
{
    private readonly MonitorService _monitors;
    private readonly List<CheckBox> _monitorSwitches = [];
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

        Loaded += OnLoaded;
        Unloaded += OnUnloaded;
        _loading = false;
    }

    protected override string SectionTitle => "布局";

    protected override void ResetScope(AppConfig config) => SettingsResetScopes.ResetLayout(config);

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
        if (_loading || _applying || CaptureSnapshot().Equals(_snapshot))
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
            UpdateMonitorPanelState();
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
            AllMonitorsRadio.IsChecked = layout.Monitors.Count == 0;
            SelectedMonitorsRadio.IsChecked = layout.Monitors.Count > 0;
            RebuildMonitors();
            UpdateMonitorPanelState();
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
            string.Join('\u001F', layout.Monitors));
    }

    private void RebuildMonitors()
    {
        MonitorPanel.Children.Clear();
        _monitorSwitches.Clear();

        var monitors = _monitors.GetMonitors();
        if (monitors.Count == 0)
        {
            var emptyHint = new TextBlock { Text = "未检测到显示器", FontSize = 12 };
            emptyHint.SetResourceReference(TextBlock.ForegroundProperty, "TextFillColorSecondaryBrush");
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

            var toggle = new CheckBox
            {
                Tag = monitor.Id,
                IsChecked = selected.Contains(monitor.Id, StringComparer.OrdinalIgnoreCase),
                Margin = new Thickness(0, 0, 0, 10),
                Content = new TextBlock
                {
                    Text = label,
                    FontSize = 13,
                    TextWrapping = TextWrapping.Wrap,
                },
            };
            AutomationProperties.SetName(toggle, label);
            toggle.Checked += OnToggleChanged;
            toggle.Unchecked += OnToggleChanged;
            _monitorSwitches.Add(toggle);
            MonitorPanel.Children.Add(toggle);
        }
    }

    private void OnMonitorModeChanged(object sender, RoutedEventArgs e)
    {
        if (_loading)
        {
            return;
        }

        if (SelectedMonitorsRadio.IsChecked == true
            && _monitorSwitches.Count > 0
            && _monitorSwitches.All(toggle => toggle.IsChecked != true))
        {
            var fallback = _monitorSwitches.FirstOrDefault(toggle =>
                toggle.Tag is string id
                && _monitors.GetMonitors().Any(monitor =>
                    monitor.IsPrimary && string.Equals(monitor.Id, id, StringComparison.OrdinalIgnoreCase)))
                ?? _monitorSwitches[0];
            _loading = true;
            try
            {
                fallback.IsChecked = true;
            }
            finally
            {
                _loading = false;
            }
        }

        ApplyFromControls();
    }

    private void ApplyFromControls()
    {
        if (_loading || _applying)
        {
            return;
        }

        var restrictMonitors = SelectedMonitorsRadio.IsChecked == true;
        var selectedMonitors = restrictMonitors
            ? _monitorSwitches
                .Where(toggle => toggle.IsChecked == true && toggle.Tag is string)
                .Select(toggle => (string)toggle.Tag)
                .ToList()
            : [];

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
            });
        }
        finally
        {
            _applying = false;
        }

        UpdateMonitorPanelState();
        _snapshot = CaptureSnapshot();
    }

    private void UpdateMonitorPanelState()
    {
        var restricted = SelectedMonitorsRadio.IsChecked == true;
        MonitorPanel.Visibility = restricted ? Visibility.Visible : Visibility.Collapsed;
        MonitorSelectionHint.Text = restricted
            ? "歌词只会出现在勾选的显示器上；至少保留一台显示器。"
            : "歌词可出现在所有已连接的显示器上。";
    }

    private void OnNumericChanged(NumberBox box, double currentValue)
    {
        if (_loading || _applying)
        {
            return;
        }

        if (box.Value is null)
        {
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

        if (sender is CheckBox { IsChecked: false } changed
            && SelectedMonitorsRadio.IsChecked == true
            && _monitorSwitches.All(toggle => toggle.IsChecked != true))
        {
            _loading = true;
            try
            {
                changed.IsChecked = true;
            }
            finally
            {
                _loading = false;
            }

            Notify("指定显示器模式下至少需要保留一台显示器");
            return;
        }

        ApplyFromControls();
    }

    private readonly record struct LayoutSnapshot(
        int MaxVisibleLines,
        double Margin,
        double Gap,
        double MaxWidthRatio,
        bool AvoidOverlap,
        string Monitors);
}
