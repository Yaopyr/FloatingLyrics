using System;
using System.Windows;
using System.Windows.Controls;
using FloatingLyrics.App.Settings.Controls;
using FloatingLyrics.Core.Config;
using UserControl = System.Windows.Controls.UserControl;

namespace FloatingLyrics.App.Settings.Panels;

/// <summary>
/// The layout row under the stage: visible-line count, screen margin, line gap,
/// max width ratio and the overlap-avoidance toggle. Every numeric item is a
/// slider plus a HandyControl numeric box plus a unit label. Writes go through
/// <see cref="SettingsSession.Update"/>, so the window's existing
/// <c>Changed</c> handling rebuilds the stage; this control has no second
/// refresh path.
/// </summary>
public sealed partial class LayoutBar : UserControl, IDisposable
{
    private SettingsSession? _session;
    private bool _syncing;
    private bool _disposed;

    public LayoutBar()
    {
        InitializeComponent();

        NumericRow.Wire(LinesSlider, LinesBox);
        NumericRow.Wire(MarginSlider, MarginBox);
        NumericRow.Wire(GapSlider, GapBox);
        NumericRow.Wire(WidthSlider, WidthBox);

        // NumericRow keeps the box and the slider in sync, so listening to the
        // sliders covers edits made in either control.
        LinesSlider.ValueChanged += OnSliderValueChanged;
        MarginSlider.ValueChanged += OnSliderValueChanged;
        GapSlider.ValueChanged += OnSliderValueChanged;
        WidthSlider.ValueChanged += OnSliderValueChanged;
        AvoidOverlapToggle.Checked += OnAvoidOverlapChanged;
        AvoidOverlapToggle.Unchecked += OnAvoidOverlapChanged;
    }

    /// <summary>Raised when the user asks to restore the layout scope's defaults.</summary>
    internal event EventHandler? ResetRequested;

    /// <summary>Binds the control to the session and shows the current values.</summary>
    internal void Initialize(SettingsSession session)
    {
        ArgumentNullException.ThrowIfNull(session);

        _session = session;
        _session.Changed += OnSessionChanged;
        ApplyConfig(_session.Current);
    }

    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        LinesSlider.ValueChanged -= OnSliderValueChanged;
        MarginSlider.ValueChanged -= OnSliderValueChanged;
        GapSlider.ValueChanged -= OnSliderValueChanged;
        WidthSlider.ValueChanged -= OnSliderValueChanged;
        AvoidOverlapToggle.Checked -= OnAvoidOverlapChanged;
        AvoidOverlapToggle.Unchecked -= OnAvoidOverlapChanged;

        if (_session is not null)
        {
            _session.Changed -= OnSessionChanged;
            _session = null;
        }
    }

    private void OnSessionChanged(AppConfig config) => ApplyConfig(config);

    private void ApplyConfig(AppConfig config)
    {
        if (_disposed)
        {
            return;
        }

        _syncing = true;
        try
        {
            var layout = config.Layout;
            LinesSlider.Value = Math.Clamp(layout.MaxVisibleLines, 1, 5);
            MarginSlider.Value = Math.Clamp(layout.Margin, 0, 200);
            GapSlider.Value = Math.Clamp(layout.Gap, 0, 100);
            WidthSlider.Value = Math.Clamp(layout.MaxWidthRatio * 100, 30, 100);
            AvoidOverlapToggle.IsChecked = layout.AvoidOverlap;
        }
        finally
        {
            _syncing = false;
        }
    }

    private void OnSliderValueChanged(object sender, RoutedPropertyChangedEventArgs<double> e)
    {
        if (_syncing || _disposed || _session is null)
        {
            return;
        }

        var slider = (Slider)sender;
        if (ReferenceEquals(slider, LinesSlider))
        {
            var value = (int)Math.Round(slider.Value);
            _session.Update(config => config.Layout.MaxVisibleLines = value);
        }
        else if (ReferenceEquals(slider, MarginSlider))
        {
            var value = slider.Value;
            _session.Update(config => config.Layout.Margin = value);
        }
        else if (ReferenceEquals(slider, GapSlider))
        {
            var value = slider.Value;
            _session.Update(config => config.Layout.Gap = value);
        }
        else if (ReferenceEquals(slider, WidthSlider))
        {
            var value = slider.Value / 100.0;
            _session.Update(config => config.Layout.MaxWidthRatio = value);
        }
    }

    private void OnAvoidOverlapChanged(object sender, RoutedEventArgs e)
    {
        if (_syncing || _disposed || _session is null)
        {
            return;
        }

        var value = AvoidOverlapToggle.IsChecked == true;
        _session.Update(config => config.Layout.AvoidOverlap = value);
    }

    private void OnResetClick(object sender, RoutedEventArgs e) =>
        ResetRequested?.Invoke(this, EventArgs.Empty);
}
