using System.Windows;
using System.Windows.Controls;
using FloatingLyrics.App.Configuration;
using FloatingLyrics.App.Settings.Controls;
using FloatingLyrics.Core.Config;
using Wpf.Ui.Controls;
using ToggleSwitch = Wpf.Ui.Controls.ToggleSwitch;

namespace FloatingLyrics.App.Settings.Pages;

/// <summary>
/// Animation settings. Controls are populated under <see cref="_loading"/> so
/// loading the config never schedules a save, and any user change writes the
/// complete animation block through <see cref="ConfigService.Update"/>.
/// </summary>
public partial class AnimationPage : SettingsPageBase
{
    private static readonly SettingOption[] PerspectiveDirectionOptions =
    [
        new("随机", PerspectiveDirection.Random),
        new("左远右近", PerspectiveDirection.LeftFarRightNear),
        new("右远左近", PerspectiveDirection.RightFarLeftNear),
    ];

    private static readonly SettingOption[] MotionModeOptions =
    [
        new("整句", MotionMode.WholeLine),
        new("单字", MotionMode.PerCharacter),
    ];

    private bool _loading = true;
    private bool _applying;

    public AnimationPage(ConfigService config, Action<string, bool> notify)
        : base(config, notify)
    {
        InitializeComponent();

        NumericField.Wire(SpeedSlider, SpeedBox);
        SpeedBox.ValueChanged += (_, _) =>
            OnNumericChanged(SpeedBox, Config.Current.Animation.SpeedMultiplier);
        NumericField.Wire(JitterPixelsSlider, JitterPixelsBox);
        JitterPixelsBox.ValueChanged += (_, _) =>
            OnNumericChanged(JitterPixelsBox, Config.Current.Animation.JitterPixels);
        NumericField.Wire(JitterDegreesSlider, JitterDegreesBox);
        JitterDegreesBox.ValueChanged += (_, _) =>
            OnNumericChanged(JitterDegreesBox, Config.Current.Animation.JitterDegrees);
        NumericField.Wire(FadeOutSlider, FadeOutBox);
        FadeOutBox.ValueChanged += (_, _) =>
            OnNumericChanged(FadeOutBox, Config.Current.Animation.FadeOutMs);
        NumericField.Wire(MusicReactiveIntensitySlider, MusicReactiveIntensityBox);
        MusicReactiveIntensityBox.ValueChanged += (_, _) =>
            OnNumericChanged(
                MusicReactiveIntensityBox,
                Config.Current.Animation.MusicReactiveIntensity * 100.0);
        NumericField.Wire(GlitchIntensitySlider, GlitchIntensityBox);
        GlitchIntensityBox.ValueChanged += (_, _) =>
            OnNumericChanged(
                GlitchIntensityBox,
                Config.Current.Animation.GlitchIntensity * 100.0);
        NumericField.Wire(GlitchIntervalSlider, GlitchIntervalBox);
        GlitchIntervalBox.ValueChanged += (_, _) =>
            OnNumericChanged(GlitchIntervalBox, Config.Current.Animation.GlitchIntervalSeconds);
        NumericField.Wire(PerspectiveYawSlider, PerspectiveYawBox);
        PerspectiveYawBox.ValueChanged += (_, _) =>
            OnNumericChanged(PerspectiveYawBox, Config.Current.Animation.PerspectiveYawMax);
        NumericField.Wire(PerspectivePitchSlider, PerspectivePitchBox);
        PerspectivePitchBox.ValueChanged += (_, _) =>
            OnNumericChanged(PerspectivePitchBox, Config.Current.Animation.PerspectivePitchMax);
        NumericField.Wire(PerspectiveRollSlider, PerspectiveRollBox);
        PerspectiveRollBox.ValueChanged += (_, _) =>
            OnNumericChanged(PerspectiveRollBox, Config.Current.Animation.PerspectiveRollMax);
        NumericField.Wire(PerspectiveStrengthSlider, PerspectiveStrengthBox);
        PerspectiveStrengthBox.ValueChanged += (_, _) =>
            OnNumericChanged(
                PerspectiveStrengthBox,
                Config.Current.Animation.PerspectiveStrength * 100.0);
        NumericField.Wire(FloatAmplitudeSlider, FloatAmplitudeBox);
        FloatAmplitudeBox.ValueChanged += (_, _) =>
            OnNumericChanged(FloatAmplitudeBox, Config.Current.Animation.FloatAmplitude);
        NumericField.Wire(FloatSpeedSlider, FloatSpeedBox);
        FloatSpeedBox.ValueChanged += (_, _) =>
            OnNumericChanged(FloatSpeedBox, Config.Current.Animation.FloatSpeed);
        NumericField.Wire(ShakeAmplitudeSlider, ShakeAmplitudeBox);
        ShakeAmplitudeBox.ValueChanged += (_, _) =>
            OnNumericChanged(ShakeAmplitudeBox, Config.Current.Animation.ShakeAmplitude);

        foreach (var toggle in new ToggleSwitch[]
                 {
                     ElasticSwitch, RotateSwitch, FlyInSwitch, ColorGlowSwitch,
                     ExitFadeSwitch, ExitScatterSwitch, ExitFloatUpSwitch,
                     ExitShrinkSwitch, ExitReverseSwitch, ExitDustSwitch,
                     ExitGlitchRgbSplitSwitch, ExitGlitchSliceSwitch, ExitGlitchStaticSwitch,
                     MusicReactiveSwitch, GlitchBurstSwitch, GlitchPersistentSwitch,
                     Perspective3DSwitch,
                 })
        {
            toggle.Checked += OnToggleChanged;
            toggle.Unchecked += OnToggleChanged;
        }

        PerspectiveDirectionBox.ItemsSource = PerspectiveDirectionOptions;
        MotionModeBox.ItemsSource = MotionModeOptions;

        Loaded += OnLoaded;
        Unloaded += OnUnloaded;
        _loading = false;
    }

    protected override string SectionTitle => "动效";

    protected override void ResetScope(AppConfig config) =>
        SettingsResetScopes.ResetAnimation(config);

    protected override void ReloadFromConfig() => LoadFromConfig();

    private async void OnResetPageClick(object sender, RoutedEventArgs e) => await ResetPageAsync();

    private void OnLoaded(object sender, RoutedEventArgs e)
    {
        Config.Changed += OnConfigChanged;
        LoadFromConfig();
    }

    private void OnUnloaded(object sender, RoutedEventArgs e)
    {
        Config.Changed -= OnConfigChanged;
    }

    private void OnConfigChanged(AppConfig config)
    {
        if (_loading || _applying)
        {
            return;
        }

        LoadFromConfig();
    }

    private void LoadFromConfig()
    {
        var animation = Config.Current.Animation;

        _loading = true;
        try
        {
            ElasticSwitch.IsChecked = animation.Elastic;
            RotateSwitch.IsChecked = animation.Rotate;
            FlyInSwitch.IsChecked = animation.FlyIn;
            ColorGlowSwitch.IsChecked = animation.ColorGlow;
            SpeedBox.Value = animation.SpeedMultiplier;
            SpeedSlider.Value = animation.SpeedMultiplier;
            JitterPixelsBox.Value = animation.JitterPixels;
            JitterPixelsSlider.Value = animation.JitterPixels;
            JitterDegreesBox.Value = animation.JitterDegrees;
            JitterDegreesSlider.Value = animation.JitterDegrees;
            FadeOutBox.Value = animation.FadeOutMs;
            FadeOutSlider.Value = animation.FadeOutMs;
            MusicReactiveSwitch.IsChecked = animation.MusicReactiveEnabled;
            MusicReactiveIntensityBox.Value = animation.MusicReactiveIntensity * 100.0;
            MusicReactiveIntensitySlider.Value = animation.MusicReactiveIntensity * 100.0;
            GlitchBurstSwitch.IsChecked = animation.GlitchBurst;
            GlitchPersistentSwitch.IsChecked = animation.GlitchPersistent;
            GlitchIntensityBox.Value = animation.GlitchIntensity * 100.0;
            GlitchIntensitySlider.Value = animation.GlitchIntensity * 100.0;
            GlitchIntervalBox.Value = animation.GlitchIntervalSeconds;
            GlitchIntervalSlider.Value = animation.GlitchIntervalSeconds;
            Perspective3DSwitch.IsChecked = animation.Perspective3D;
            PerspectiveYawBox.Value = animation.PerspectiveYawMax;
            PerspectiveYawSlider.Value = animation.PerspectiveYawMax;
            PerspectivePitchBox.Value = animation.PerspectivePitchMax;
            PerspectivePitchSlider.Value = animation.PerspectivePitchMax;
            PerspectiveRollBox.Value = animation.PerspectiveRollMax;
            PerspectiveRollSlider.Value = animation.PerspectiveRollMax;
            PerspectiveStrengthBox.Value = animation.PerspectiveStrength * 100.0;
            PerspectiveStrengthSlider.Value = animation.PerspectiveStrength * 100.0;
            PerspectiveDirectionBox.SelectedValue = animation.PerspectiveDirection;
            FloatAmplitudeBox.Value = animation.FloatAmplitude;
            FloatAmplitudeSlider.Value = animation.FloatAmplitude;
            FloatSpeedBox.Value = animation.FloatSpeed;
            FloatSpeedSlider.Value = animation.FloatSpeed;
            ShakeAmplitudeBox.Value = animation.ShakeAmplitude;
            ShakeAmplitudeSlider.Value = animation.ShakeAmplitude;
            MotionModeBox.SelectedValue = animation.MotionMode;
            LoadExitEffects(animation);
            UpdateGlitchControlState();
        }
        finally
        {
            _loading = false;
        }
    }

    private void ApplyFromControls()
    {
        if (_loading || _applying)
        {
            return;
        }

        var exitEffects = ExitOptionSwitches()
            .Where(option => option.Switch.IsChecked == true)
            .Select(option => option.Effect)
            .ToList();
        if (exitEffects.Count == 0)
        {
            // Keep at least one exit effect selected.
            LoadExitEffects(Config.Current.Animation);
            return;
        }

        var direction = PerspectiveDirectionBox.SelectedValue is PerspectiveDirection selectedDirection
            ? selectedDirection
            : PerspectiveDirection.Random;
        var motionMode = MotionModeBox.SelectedValue is MotionMode selectedMotionMode
            ? selectedMotionMode
            : MotionMode.WholeLine;

        _applying = true;
        try
        {
            Config.Update(config =>
            {
                var animation = config.Animation;
                animation.Elastic = ElasticSwitch.IsChecked == true;
                animation.Rotate = RotateSwitch.IsChecked == true;
                animation.FlyIn = FlyInSwitch.IsChecked == true;
                animation.ColorGlow = ColorGlowSwitch.IsChecked == true;
                animation.SpeedMultiplier =
                    SpeedBox.Value ?? config.Animation.SpeedMultiplier;
                animation.JitterPixels =
                    JitterPixelsBox.Value ?? config.Animation.JitterPixels;
                animation.JitterDegrees =
                    JitterDegreesBox.Value ?? config.Animation.JitterDegrees;
                animation.FadeOutMs =
                    (int)Math.Round(FadeOutBox.Value ?? config.Animation.FadeOutMs);
                animation.MusicReactiveEnabled = MusicReactiveSwitch.IsChecked == true;
                animation.MusicReactiveIntensity =
                    (MusicReactiveIntensityBox.Value
                        ?? config.Animation.MusicReactiveIntensity * 100.0) / 100.0;
                animation.Perspective3D = Perspective3DSwitch.IsChecked == true;
                animation.PerspectiveYawMax =
                    PerspectiveYawBox.Value ?? config.Animation.PerspectiveYawMax;
                animation.PerspectivePitchMax =
                    PerspectivePitchBox.Value ?? config.Animation.PerspectivePitchMax;
                animation.PerspectiveRollMax =
                    PerspectiveRollBox.Value ?? config.Animation.PerspectiveRollMax;
                animation.PerspectiveStrength =
                    (PerspectiveStrengthBox.Value ?? config.Animation.PerspectiveStrength * 100.0) / 100.0;
                animation.PerspectiveDirection = direction;
                animation.FloatAmplitude =
                    FloatAmplitudeBox.Value ?? config.Animation.FloatAmplitude;
                animation.FloatSpeed =
                    FloatSpeedBox.Value ?? config.Animation.FloatSpeed;
                animation.ShakeAmplitude =
                    ShakeAmplitudeBox.Value ?? config.Animation.ShakeAmplitude;
                animation.MotionMode = motionMode;
                animation.GlitchBurst = GlitchBurstSwitch.IsChecked == true;
                animation.GlitchPersistent = GlitchPersistentSwitch.IsChecked == true;
                animation.GlitchIntensity =
                    (GlitchIntensityBox.Value
                        ?? config.Animation.GlitchIntensity * 100.0) / 100.0;
                animation.GlitchIntervalSeconds =
                    GlitchIntervalBox.Value ?? config.Animation.GlitchIntervalSeconds;
                animation.ExitEffects = [.. exitEffects];
                animation.ExitEffect = exitEffects[0];
            });
        }
        finally
        {
            _applying = false;
        }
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
        UpdateGlitchControlState();
    }

    private void OnSelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_loading)
        {
            return;
        }

        ApplyFromControls();
    }

    private IEnumerable<(ToggleSwitch Switch, ExitEffect Effect)> ExitOptionSwitches()
    {
        yield return (ExitFadeSwitch, ExitEffect.Fade);
        yield return (ExitScatterSwitch, ExitEffect.Scatter);
        yield return (ExitFloatUpSwitch, ExitEffect.FloatUp);
        yield return (ExitShrinkSwitch, ExitEffect.Shrink);
        yield return (ExitReverseSwitch, ExitEffect.ReversePerCharacter);
        yield return (ExitDustSwitch, ExitEffect.Dust);
        yield return (ExitGlitchRgbSplitSwitch, ExitEffect.GlitchRgbSplit);
        yield return (ExitGlitchSliceSwitch, ExitEffect.GlitchSlice);
        yield return (ExitGlitchStaticSwitch, ExitEffect.GlitchStatic);
    }

    private void UpdateGlitchControlState()
    {
        var anyGlitch = GlitchBurstSwitch.IsChecked == true || GlitchPersistentSwitch.IsChecked == true;
        GlitchIntensityRow.IsEnabled = anyGlitch;
        GlitchIntervalRow.IsEnabled = GlitchBurstSwitch.IsChecked == true;
    }

    private void LoadExitEffects(AnimationConfig animation)
    {
        var effects = animation.ExitEffects is { Count: > 0 }
            ? animation.ExitEffects
            : [animation.ExitEffect];
        var wasLoading = _loading;
        _loading = true;
        try
        {
            foreach (var (toggle, effect) in ExitOptionSwitches())
            {
                toggle.IsChecked = effects.Contains(effect);
            }
        }
        finally
        {
            _loading = wasLoading;
        }
    }
}
