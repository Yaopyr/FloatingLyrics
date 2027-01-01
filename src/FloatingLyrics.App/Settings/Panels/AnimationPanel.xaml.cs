using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using FloatingLyrics.App.Settings.Controls;
using FloatingLyrics.Core.Config;
using ComboBox = System.Windows.Controls.ComboBox;
using UserControl = System.Windows.Controls.UserControl;

namespace FloatingLyrics.App.Settings.Panels;

/// <summary>
/// The animation inspector: the multi-select entrance and exit effect chips,
/// rhythm, music reactivity, and the always-visible cards for 3D perspective,
/// float and shake, and glitch. Every numeric item is a slider plus a
/// HandyControl numeric box plus a unit label. Writes go through
/// <see cref="SettingsSession.Update"/> so the window's existing
/// <c>Changed</c> handling rebuilds the stage; this control has no second
/// refresh path. An external reload only refreshes the controls.
/// </summary>
public sealed partial class AnimationPanel : UserControl, IDisposable
{
    private const double DisabledOpacity = 0.45;
    private const string LastExitEffectTooltip = "至少保留一个退场效果";

    private static readonly SettingOption[] MotionModeOptions =
    [
        new("整句", MotionMode.WholeLine),
        new("单字", MotionMode.PerCharacter),
    ];

    private static readonly (EntranceEffect Effect, string Label)[] EntranceEffectOptions =
    [
        (EntranceEffect.Elastic, "弹性缩放"),
        (EntranceEffect.Rotate, "旋转"),
        (EntranceEffect.FlyIn, "飞入"),
    ];

    private static readonly (ExitEffect Effect, string Label)[] ExitEffectOptions =
    [
        (ExitEffect.Fade, "淡出"),
        (ExitEffect.Scatter, "散开"),
        (ExitEffect.FloatUp, "上浮"),
        (ExitEffect.Shrink, "缩小"),
        (ExitEffect.ReversePerCharacter, "逐字反向"),
        (ExitEffect.Dust, "尘埃"),
        (ExitEffect.GlitchRgbSplit, "故障色差"),
        (ExitEffect.GlitchSlice, "故障切片"),
        (ExitEffect.GlitchStatic, "故障雪花"),
    ];

    private static readonly (GlitchBurstEffect Effect, string Label)[] GlitchBurstOptions =
    [
        (GlitchBurstEffect.RgbSplit, "色差"),
        (GlitchBurstEffect.Slice, "切片"),
        (GlitchBurstEffect.Static, "雪花"),
        (GlitchBurstEffect.LineShift, "横移"),
        (GlitchBurstEffect.OpacityDip, "亮度抖动"),
    ];

    private static readonly (GlitchPersistentEffect Effect, string Label)[] GlitchPersistentOptions =
    [
        (GlitchPersistentEffect.RgbSplit, "色差"),
        (GlitchPersistentEffect.Scanline, "扫描线"),
        (GlitchPersistentEffect.Static, "雪花"),
    ];

    private readonly ExitEffectSelection _exitSelection = new();
    private readonly Dictionary<ExitEffect, ToggleButton> _exitChips = [];
    private readonly Dictionary<EntranceEffect, ToggleButton> _entranceChips = [];
    private readonly Dictionary<GlitchBurstEffect, ToggleButton> _glitchBurstChips = [];
    private readonly Dictionary<GlitchPersistentEffect, ToggleButton> _glitchPersistentChips = [];
    private SettingsSession? _session;
    private bool _syncing;
    private bool _disposed;

    public AnimationPanel()
    {
        InitializeComponent();

        NumericRow.Wire(FadeOutSlider, FadeOutBox);
        NumericRow.Wire(SpeedSlider, SpeedBox);
        NumericRow.Wire(JitterPixelsSlider, JitterPixelsBox);
        NumericRow.Wire(JitterDegreesSlider, JitterDegreesBox);
        NumericRow.Wire(MusicReactiveIntensitySlider, MusicReactiveIntensityBox);
        NumericRow.Wire(PerspectiveYawSlider, PerspectiveYawBox);
        NumericRow.Wire(PerspectivePitchSlider, PerspectivePitchBox);
        NumericRow.Wire(PerspectiveRollSlider, PerspectiveRollBox);
        NumericRow.Wire(PerspectiveStrengthSlider, PerspectiveStrengthBox);
        NumericRow.Wire(PerspectiveParallaxAmountSlider, PerspectiveParallaxAmountBox);
        NumericRow.Wire(FloatAmplitudeSlider, FloatAmplitudeBox);
        NumericRow.Wire(FloatSpeedSlider, FloatSpeedBox);
        NumericRow.Wire(ShakeAmplitudeSlider, ShakeAmplitudeBox);
        NumericRow.Wire(GlitchIntensitySlider, GlitchIntensityBox);
        NumericRow.Wire(GlitchIntervalSlider, GlitchIntervalBox);

        // NumericRow keeps each box and slider in sync, so the slider event
        // covers edits made in either control.
        FadeOutSlider.ValueChanged += OnSliderValueChanged;
        SpeedSlider.ValueChanged += OnSliderValueChanged;
        JitterPixelsSlider.ValueChanged += OnSliderValueChanged;
        JitterDegreesSlider.ValueChanged += OnSliderValueChanged;
        MusicReactiveIntensitySlider.ValueChanged += OnSliderValueChanged;
        PerspectiveYawSlider.ValueChanged += OnSliderValueChanged;
        PerspectivePitchSlider.ValueChanged += OnSliderValueChanged;
        PerspectiveRollSlider.ValueChanged += OnSliderValueChanged;
        PerspectiveStrengthSlider.ValueChanged += OnSliderValueChanged;
        PerspectiveParallaxAmountSlider.ValueChanged += OnSliderValueChanged;
        FloatAmplitudeSlider.ValueChanged += OnSliderValueChanged;
        FloatSpeedSlider.ValueChanged += OnSliderValueChanged;
        ShakeAmplitudeSlider.ValueChanged += OnSliderValueChanged;
        GlitchIntensitySlider.ValueChanged += OnSliderValueChanged;
        GlitchIntervalSlider.ValueChanged += OnSliderValueChanged;

        MusicReactiveToggle.Checked += OnToggleChanged;
        MusicReactiveToggle.Unchecked += OnToggleChanged;
        Perspective3DToggle.Checked += OnToggleChanged;
        Perspective3DToggle.Unchecked += OnToggleChanged;
        PerspectiveParallaxToggle.Checked += OnToggleChanged;
        PerspectiveParallaxToggle.Unchecked += OnToggleChanged;

        MotionModeBox.SelectionChanged += OnSelectionChanged;

        LoadOptions();
        CreateEntranceEffectChips();
        CreateExitEffectChips();
        CreateGlitchBurstChips();
        CreateGlitchPersistentChips();
    }

    /// <summary>Title shown above the panel body.</summary>
    internal string SectionTitle => TitleText.Text;

    /// <summary>Raised when the user asks to restore this scope's defaults.</summary>
    internal event EventHandler? ResetRequested;

    /// <summary>Returns the chip for an entrance effect; used by the UI and tests.</summary>
    internal ToggleButton EntranceEffectChip(EntranceEffect effect) => _entranceChips[effect];

    /// <summary>Returns the chip for an exit effect; used by the UI and tests.</summary>
    internal ToggleButton ExitEffectChip(ExitEffect effect) => _exitChips[effect];

    /// <summary>Returns the chip for a display-burst component; used by the UI and tests.</summary>
    internal ToggleButton GlitchBurstChip(GlitchBurstEffect effect) => _glitchBurstChips[effect];

    /// <summary>Returns the chip for a persistent component; used by the UI and tests.</summary>
    internal ToggleButton GlitchPersistentChip(GlitchPersistentEffect effect) =>
        _glitchPersistentChips[effect];

    /// <summary>Current exit-effect selection, in the order written to config.</summary>
    internal IReadOnlyList<ExitEffect> SelectedExitEffects => _exitSelection.Selected;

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

        FadeOutSlider.ValueChanged -= OnSliderValueChanged;
        SpeedSlider.ValueChanged -= OnSliderValueChanged;
        JitterPixelsSlider.ValueChanged -= OnSliderValueChanged;
        JitterDegreesSlider.ValueChanged -= OnSliderValueChanged;
        MusicReactiveIntensitySlider.ValueChanged -= OnSliderValueChanged;
        PerspectiveYawSlider.ValueChanged -= OnSliderValueChanged;
        PerspectivePitchSlider.ValueChanged -= OnSliderValueChanged;
        PerspectiveRollSlider.ValueChanged -= OnSliderValueChanged;
        PerspectiveStrengthSlider.ValueChanged -= OnSliderValueChanged;
        PerspectiveParallaxAmountSlider.ValueChanged -= OnSliderValueChanged;
        FloatAmplitudeSlider.ValueChanged -= OnSliderValueChanged;
        FloatSpeedSlider.ValueChanged -= OnSliderValueChanged;
        ShakeAmplitudeSlider.ValueChanged -= OnSliderValueChanged;
        GlitchIntensitySlider.ValueChanged -= OnSliderValueChanged;
        GlitchIntervalSlider.ValueChanged -= OnSliderValueChanged;

        MusicReactiveToggle.Checked -= OnToggleChanged;
        MusicReactiveToggle.Unchecked -= OnToggleChanged;
        Perspective3DToggle.Checked -= OnToggleChanged;
        Perspective3DToggle.Unchecked -= OnToggleChanged;
        PerspectiveParallaxToggle.Checked -= OnToggleChanged;
        PerspectiveParallaxToggle.Unchecked -= OnToggleChanged;

        MotionModeBox.SelectionChanged -= OnSelectionChanged;

        foreach (var chip in _entranceChips.Values)
        {
            chip.Click -= OnEntranceChipClick;
        }

        foreach (var chip in _exitChips.Values)
        {
            chip.Click -= OnExitEffectChipClick;
        }

        foreach (var chip in _glitchBurstChips.Values)
        {
            chip.Click -= OnGlitchBurstChipClick;
        }

        foreach (var chip in _glitchPersistentChips.Values)
        {
            chip.Click -= OnGlitchPersistentChipClick;
        }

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

        var animation = config.Animation;

        _syncing = true;
        try
        {
            _entranceChips[EntranceEffect.Elastic].IsChecked = animation.Elastic;
            _entranceChips[EntranceEffect.Rotate].IsChecked = animation.Rotate;
            _entranceChips[EntranceEffect.FlyIn].IsChecked = animation.FlyIn;

            _exitSelection.Load(animation.ExitEffects);
            SyncExitEffectChips();
            FadeOutSlider.Value = Math.Clamp(animation.FadeOutMs, 0, 1000);

            SpeedSlider.Value = Math.Clamp(animation.SpeedMultiplier, 0.3, 2.0);
            JitterPixelsSlider.Value = Math.Clamp(animation.JitterPixels, 0, 8);
            JitterDegreesSlider.Value = Math.Clamp(animation.JitterDegrees, 0, 10);

            MusicReactiveToggle.IsChecked = animation.MusicReactiveEnabled;
            MusicReactiveIntensitySlider.Value =
                Math.Clamp(animation.MusicReactiveIntensity * 100.0, 0, 30);

            Perspective3DToggle.IsChecked = animation.Perspective3D;
            PerspectiveParallaxToggle.IsChecked = animation.PerspectiveParallax;
            PerspectiveYawSlider.Value = Math.Clamp(animation.PerspectiveYawMax, 0, 60);
            PerspectivePitchSlider.Value = Math.Clamp(animation.PerspectivePitchMax, 0, 40);
            PerspectiveRollSlider.Value = Math.Clamp(animation.PerspectiveRollMax, 0, 20);
            PerspectiveStrengthSlider.Value =
                Math.Clamp(animation.PerspectiveStrength * 100.0, 0, 100);
            PerspectiveParallaxAmountSlider.Value =
                Math.Clamp(animation.PerspectiveParallaxAmount * 100.0, 10, 100);

            MotionModeBox.SelectedValue = animation.MotionMode;
            FloatAmplitudeSlider.Value = Math.Clamp(animation.FloatAmplitude, 0, 16);
            FloatSpeedSlider.Value = Math.Clamp(animation.FloatSpeed, 0.2, 2.5);
            ShakeAmplitudeSlider.Value = Math.Clamp(animation.ShakeAmplitude, 0, 8);

            SyncGlitchBurstChips(animation);
            SyncGlitchPersistentChips(animation);
            GlitchIntensitySlider.Value = Math.Clamp(animation.GlitchIntensity * 100.0, 0, 100);
            GlitchIntervalSlider.Value = Math.Clamp(animation.GlitchIntervalSeconds, 3, 15);

            // Apply the enable/disable rules while _syncing is still set: a
            // control that an external reload just disabled can raise focus
            // events, and those must not write back.
            UpdateEnabledStates(animation);
            UpdateExitEffectLockState();
        }
        finally
        {
            _syncing = false;
        }
    }

    private void UpdateEnabledStates(AnimationConfig animation)
    {
        var music = animation.MusicReactiveEnabled;
        SetRowEnabled(MusicReactiveIntensityRow, music);
        MusicReactiveIntensityHint.Visibility = music ? Visibility.Collapsed : Visibility.Visible;

        var perspective = animation.Perspective3D || animation.PerspectiveParallax;
        SetRowEnabled(PerspectiveYawRow, perspective);
        SetRowEnabled(PerspectivePitchRow, perspective);
        SetRowEnabled(PerspectiveRollRow, perspective);
        SetRowEnabled(PerspectiveStrengthRow, perspective);
        SetRowEnabled(PerspectiveParallaxAmountRow, animation.PerspectiveParallax);
        PerspectiveHint.Visibility = perspective ? Visibility.Collapsed : Visibility.Visible;

        var anyGlitch = animation.GlitchBurstEffects.Count > 0
            || animation.GlitchPersistentEffects.Count > 0;
        SetRowEnabled(GlitchIntensityRow, anyGlitch);
        GlitchIntensityHint.Visibility = anyGlitch ? Visibility.Collapsed : Visibility.Visible;

        var burst = animation.GlitchBurstEffects.Count > 0;
        SetRowEnabled(GlitchIntervalRow, burst);
        GlitchIntervalHint.Visibility = burst ? Visibility.Collapsed : Visibility.Visible;
    }

    private static void SetRowEnabled(FrameworkElement row, bool enabled)
    {
        row.IsEnabled = enabled;
        row.Opacity = enabled ? 1.0 : DisabledOpacity;
    }

    private void OnSliderValueChanged(object sender, RoutedPropertyChangedEventArgs<double> e)
    {
        if (_syncing || _disposed || _session is null)
        {
            return;
        }

        var slider = (Slider)sender;
        if (ReferenceEquals(slider, FadeOutSlider))
        {
            var value = (int)Math.Round(slider.Value);
            _session.Update(config => config.Animation.FadeOutMs = value);
        }
        else if (ReferenceEquals(slider, SpeedSlider))
        {
            var value = Math.Clamp(slider.Value, 0.3, 2.0);
            _session.Update(config => config.Animation.SpeedMultiplier = value);
        }
        else if (ReferenceEquals(slider, JitterPixelsSlider))
        {
            var value = Math.Clamp(slider.Value, 0, 8);
            _session.Update(config => config.Animation.JitterPixels = value);
        }
        else if (ReferenceEquals(slider, JitterDegreesSlider))
        {
            var value = Math.Clamp(slider.Value, 0, 10);
            _session.Update(config => config.Animation.JitterDegrees = value);
        }
        else if (ReferenceEquals(slider, MusicReactiveIntensitySlider))
        {
            var value = Math.Clamp(slider.Value / 100.0, 0, 0.3);
            _session.Update(config => config.Animation.MusicReactiveIntensity = value);
        }
        else if (ReferenceEquals(slider, PerspectiveYawSlider))
        {
            var value = Math.Clamp(slider.Value, 0, 60);
            _session.Update(config => config.Animation.PerspectiveYawMax = value);
        }
        else if (ReferenceEquals(slider, PerspectivePitchSlider))
        {
            var value = Math.Clamp(slider.Value, 0, 40);
            _session.Update(config => config.Animation.PerspectivePitchMax = value);
        }
        else if (ReferenceEquals(slider, PerspectiveRollSlider))
        {
            var value = Math.Clamp(slider.Value, 0, 20);
            _session.Update(config => config.Animation.PerspectiveRollMax = value);
        }
        else if (ReferenceEquals(slider, PerspectiveStrengthSlider))
        {
            var value = Math.Clamp(slider.Value / 100.0, 0, 1);
            _session.Update(config => config.Animation.PerspectiveStrength = value);
        }
        else if (ReferenceEquals(slider, PerspectiveParallaxAmountSlider))
        {
            var value = Math.Clamp(slider.Value / 100.0, 0.1, 1);
            _session.Update(config => config.Animation.PerspectiveParallaxAmount = value);
        }
        else if (ReferenceEquals(slider, FloatAmplitudeSlider))
        {
            var value = Math.Clamp(slider.Value, 0, 16);
            _session.Update(config => config.Animation.FloatAmplitude = value);
        }
        else if (ReferenceEquals(slider, FloatSpeedSlider))
        {
            var value = Math.Clamp(slider.Value, 0.2, 2.5);
            _session.Update(config => config.Animation.FloatSpeed = value);
        }
        else if (ReferenceEquals(slider, ShakeAmplitudeSlider))
        {
            var value = Math.Clamp(slider.Value, 0, 8);
            _session.Update(config => config.Animation.ShakeAmplitude = value);
        }
        else if (ReferenceEquals(slider, GlitchIntensitySlider))
        {
            var value = Math.Clamp(slider.Value / 100.0, 0, 1);
            _session.Update(config => config.Animation.GlitchIntensity = value);
        }
        else if (ReferenceEquals(slider, GlitchIntervalSlider))
        {
            var value = Math.Clamp(slider.Value, 3, 15);
            _session.Update(config => config.Animation.GlitchIntervalSeconds = value);
        }
    }

    private void OnToggleChanged(object sender, RoutedEventArgs e)
    {
        if (_syncing || _disposed || _session is null)
        {
            return;
        }

        if (ReferenceEquals(sender, MusicReactiveToggle))
        {
            var value = MusicReactiveToggle.IsChecked == true;
            _session.Update(config => config.Animation.MusicReactiveEnabled = value);
        }
        else if (ReferenceEquals(sender, Perspective3DToggle))
        {
            var value = Perspective3DToggle.IsChecked == true;
            _session.Update(config => config.Animation.Perspective3D = value);
        }
        else if (ReferenceEquals(sender, PerspectiveParallaxToggle))
        {
            var value = PerspectiveParallaxToggle.IsChecked == true;
            _session.Update(config => config.Animation.PerspectiveParallax = value);
        }
    }

    private void OnSelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_syncing || _disposed || _session is null)
        {
            return;
        }

        var box = (ComboBox)sender;
        if (ReferenceEquals(box, MotionModeBox)
            && box.SelectedValue is MotionMode mode)
        {
            _session.Update(config => config.Animation.MotionMode = mode);
        }
    }

    private void OnExitEffectChipClick(object sender, RoutedEventArgs e)
    {
        if (_syncing || _disposed || _session is null
            || sender is not ToggleButton chip
            || chip.Tag is not ExitEffect effect)
        {
            return;
        }

        if (!_exitSelection.TryToggle(effect, chip.IsChecked == true))
        {
            // Keep the last effect checked; it cannot be cleared.
            chip.IsChecked = true;
            return;
        }

        if (_exitSelection.Selected.Count == 0)
        {
            ApplyConfig(_session.Current);
            return;
        }

        _session.Update(config =>
        {
            config.Animation.ExitEffects = [.. _exitSelection.Selected];
            config.Animation.ExitEffect = _exitSelection.Selected[0];
        });

        UpdateExitEffectLockState();
    }

    private void CreateExitEffectChips()
    {
        var style = (Style)FindResource("ChipToggleStyle");
        foreach (var (effect, label) in ExitEffectOptions)
        {
            var chip = new ToggleButton
            {
                Content = label,
                Tag = effect,
                Style = style,
            };
            AutomationProperties.SetName(chip, label);
            chip.Click += OnExitEffectChipClick;
            _exitChips[effect] = chip;
            ExitEffectChips.Children.Add(chip);
        }
    }

    private void SyncExitEffectChips()
    {
        foreach (var (effect, chip) in _exitChips)
        {
            chip.IsChecked = _exitSelection.Selected.Contains(effect);
        }
    }

    private void UpdateExitEffectLockState()
    {
        foreach (var (effect, chip) in _exitChips)
        {
            chip.ToolTip = _exitSelection.IsLocked(effect) ? LastExitEffectTooltip : null;
        }
    }

    private void CreateGlitchBurstChips()
    {
        var style = (Style)FindResource("ChipToggleStyle");
        foreach (var (effect, label) in GlitchBurstOptions)
        {
            var chip = new ToggleButton
            {
                Content = label,
                Tag = effect,
                Style = style,
            };
            AutomationProperties.SetName(chip, label);
            chip.Click += OnGlitchBurstChipClick;
            _glitchBurstChips[effect] = chip;
            GlitchBurstChips.Children.Add(chip);
        }
    }

    private void CreateGlitchPersistentChips()
    {
        var style = (Style)FindResource("ChipToggleStyle");
        foreach (var (effect, label) in GlitchPersistentOptions)
        {
            var chip = new ToggleButton
            {
                Content = label,
                Tag = effect,
                Style = style,
            };
            AutomationProperties.SetName(chip, label);
            chip.Click += OnGlitchPersistentChipClick;
            _glitchPersistentChips[effect] = chip;
            GlitchPersistentChips.Children.Add(chip);
        }
    }

    private void SyncGlitchBurstChips(AnimationConfig animation)
    {
        foreach (var (effect, chip) in _glitchBurstChips)
        {
            chip.IsChecked = animation.GlitchBurstEffects.Contains(effect);
        }
    }

    private void SyncGlitchPersistentChips(AnimationConfig animation)
    {
        foreach (var (effect, chip) in _glitchPersistentChips)
        {
            chip.IsChecked = animation.GlitchPersistentEffects.Contains(effect);
        }
    }

    private void OnGlitchBurstChipClick(object sender, RoutedEventArgs e)
    {
        if (_syncing || _disposed || _session is null)
        {
            return;
        }

        var selected = GlitchBurstOptions
            .Where(option => _glitchBurstChips[option.Effect].IsChecked == true)
            .Select(option => option.Effect)
            .ToList();
        _session.Update(config => config.Animation.GlitchBurstEffects = selected);
    }

    private void OnGlitchPersistentChipClick(object sender, RoutedEventArgs e)
    {
        if (_syncing || _disposed || _session is null)
        {
            return;
        }

        var selected = GlitchPersistentOptions
            .Where(option => _glitchPersistentChips[option.Effect].IsChecked == true)
            .Select(option => option.Effect)
            .ToList();
        _session.Update(config => config.Animation.GlitchPersistentEffects = selected);
    }

    private void CreateEntranceEffectChips()
    {
        var style = (Style)FindResource("ChipToggleStyle");
        foreach (var (effect, label) in EntranceEffectOptions)
        {
            var chip = new ToggleButton
            {
                Content = label,
                Tag = effect,
                Style = style,
            };
            AutomationProperties.SetName(chip, label);
            chip.Click += OnEntranceChipClick;
            _entranceChips[effect] = chip;
            EntranceEffectChips.Children.Add(chip);
        }
    }

    private void OnEntranceChipClick(object sender, RoutedEventArgs e)
    {
        if (_syncing || _disposed || _session is null
            || sender is not ToggleButton chip
            || chip.Tag is not EntranceEffect effect)
        {
            return;
        }

        var value = chip.IsChecked == true;
        _session.Update(config =>
        {
            switch (effect)
            {
                case EntranceEffect.Elastic:
                    config.Animation.Elastic = value;
                    break;
                case EntranceEffect.Rotate:
                    config.Animation.Rotate = value;
                    break;
                case EntranceEffect.FlyIn:
                    config.Animation.FlyIn = value;
                    break;
            }
        });
    }

    private void LoadOptions()
    {
        MotionModeBox.ItemsSource = MotionModeOptions;
    }

    private void OnResetClick(object sender, RoutedEventArgs e) =>
        ResetRequested?.Invoke(this, EventArgs.Empty);
}

/// <summary>The three independently toggleable entrance effects.</summary>
internal enum EntranceEffect { Elastic, Rotate, FlyIn }
