using System.Windows;
using System.Windows.Controls;
using FloatingLyrics.App.Configuration;
using FloatingLyrics.App.Settings.Controls;
using FloatingLyrics.Core.Config;
using Wpf.Ui.Controls;
using Button = System.Windows.Controls.Button;
using CheckBox = System.Windows.Controls.CheckBox;
using ToggleSwitch = Wpf.Ui.Controls.ToggleSwitch;

namespace FloatingLyrics.App.Settings.Pages;

public partial class AnimationPage : SettingsPageBase
{
    private static readonly SettingOption[] PerspectiveDirectionOptions =
    [
        new("每句随机", PerspectiveDirection.Random),
        new("左远右近", PerspectiveDirection.LeftFarRightNear),
        new("右远左近", PerspectiveDirection.RightFarLeftNear),
    ];

    private static readonly SettingOption[] MotionModeOptions =
    [
        new("整句一起漂浮", MotionMode.WholeLine),
        new("逐字独立漂浮", MotionMode.PerCharacter),
    ];

    private static readonly SettingOption[] ExitEffectOptions =
    [
        new("淡出", ExitEffect.Fade),
        new("散开", ExitEffect.Scatter),
        new("上浮", ExitEffect.FloatUp),
        new("缩小", ExitEffect.Shrink),
        new("逐字反向", ExitEffect.ReversePerCharacter),
        new("尘埃", ExitEffect.Dust),
        new("故障色差", ExitEffect.GlitchRgbSplit),
        new("故障切片", ExitEffect.GlitchSlice),
        new("故障雪花", ExitEffect.GlitchStatic),
    ];

    private List<ExitEffect> _lastRandomExitEffects =
        [ExitEffect.Scatter, ExitEffect.ReversePerCharacter, ExitEffect.Dust];
    private bool _randomExitMode;
    private bool _loading = true;
    private bool _applying;

    public AnimationPage(ConfigService config, Action<string, bool> notify)
        : base(config, notify)
    {
        InitializeComponent();

        WireNumeric(SpeedSlider, SpeedBox, () => Config.Current.Animation.SpeedMultiplier);
        WireNumeric(JitterPixelsSlider, JitterPixelsBox, () => Config.Current.Animation.JitterPixels);
        WireNumeric(JitterDegreesSlider, JitterDegreesBox, () => Config.Current.Animation.JitterDegrees);
        WireNumeric(FadeOutSlider, FadeOutBox, () => Config.Current.Animation.FadeOutMs);
        WireNumeric(MusicReactiveIntensitySlider, MusicReactiveIntensityBox,
            () => Config.Current.Animation.MusicReactiveIntensity * 100.0);
        WireNumeric(GlitchIntensitySlider, GlitchIntensityBox,
            () => Config.Current.Animation.GlitchIntensity * 100.0);
        WireNumeric(GlitchIntervalSlider, GlitchIntervalBox,
            () => Config.Current.Animation.GlitchIntervalSeconds);
        WireNumeric(PerspectiveYawSlider, PerspectiveYawBox,
            () => Config.Current.Animation.PerspectiveYawMax);
        WireNumeric(PerspectivePitchSlider, PerspectivePitchBox,
            () => Config.Current.Animation.PerspectivePitchMax);
        WireNumeric(PerspectiveRollSlider, PerspectiveRollBox,
            () => Config.Current.Animation.PerspectiveRollMax);
        WireNumeric(PerspectiveStrengthSlider, PerspectiveStrengthBox,
            () => Config.Current.Animation.PerspectiveStrength * 100.0);
        WireNumeric(FloatAmplitudeSlider, FloatAmplitudeBox,
            () => Config.Current.Animation.FloatAmplitude);
        WireNumeric(FloatSpeedSlider, FloatSpeedBox,
            () => Config.Current.Animation.FloatSpeed);
        WireNumeric(ShakeAmplitudeSlider, ShakeAmplitudeBox,
            () => Config.Current.Animation.ShakeAmplitude);

        foreach (var toggle in new CheckBox[]
                 {
                     ElasticSwitch, RotateSwitch, FlyInSwitch, ColorGlowSwitch,
                 })
        {
            toggle.Checked += OnToggleChanged;
            toggle.Unchecked += OnToggleChanged;
        }

        foreach (var toggle in new ToggleSwitch[]
                 {
                     MusicReactiveSwitch, GlitchBurstSwitch, GlitchPersistentSwitch,
                     Perspective3DSwitch,
                 })
        {
            toggle.Checked += OnToggleChanged;
            toggle.Unchecked += OnToggleChanged;
        }

        foreach (var (toggle, _) in ExitOptionSwitches())
        {
            toggle.Checked += OnExitEffectsChanged;
            toggle.Unchecked += OnExitEffectsChanged;
        }

        PerspectiveDirectionBox.ItemsSource = PerspectiveDirectionOptions;
        MotionModeBox.ItemsSource = MotionModeOptions;
        FixedExitEffectBox.ItemsSource = ExitEffectOptions;

        Loaded += OnLoaded;
        Unloaded += OnUnloaded;
        _loading = false;
    }

    protected override string SectionTitle => "动画与特效";

    protected override void ResetScope(AppConfig config) => SettingsResetScopes.ResetAnimation(config);

    protected override void ReloadFromConfig() => LoadFromConfig();

    private async void OnResetPageClick(object sender, RoutedEventArgs e) => await ResetPageAsync();

    private void WireNumeric(Slider slider, NumberBox box, Func<double> currentValue)
    {
        NumericField.Wire(slider, box);
        box.ValueChanged += (_, _) => OnNumericChanged(box, currentValue());
    }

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
        if (!_loading && !_applying)
        {
            LoadFromConfig();
        }
    }

    private void OnPresetClick(object sender, RoutedEventArgs e)
    {
        if (sender is not Button { Tag: string tag }
            || !Enum.TryParse<SettingsStylePreset>(tag, out var preset))
        {
            return;
        }

        _applying = true;
        try
        {
            Config.Update(config => SettingsStylePresets.Apply(config, preset));
        }
        finally
        {
            _applying = false;
        }

        LoadFromConfig();
        Notify("已应用风格预设；外观与动画设置已更新");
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
            UpdateDependentPanels();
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
                animation.SpeedMultiplier = SpeedBox.Value ?? config.Animation.SpeedMultiplier;
                animation.JitterPixels = JitterPixelsBox.Value ?? config.Animation.JitterPixels;
                animation.JitterDegrees = JitterDegreesBox.Value ?? config.Animation.JitterDegrees;
                animation.FadeOutMs = (int)Math.Round(FadeOutBox.Value ?? config.Animation.FadeOutMs);
                animation.MusicReactiveEnabled = MusicReactiveSwitch.IsChecked == true;
                animation.MusicReactiveIntensity =
                    (MusicReactiveIntensityBox.Value
                        ?? config.Animation.MusicReactiveIntensity * 100.0) / 100.0;
                animation.Perspective3D = Perspective3DSwitch.IsChecked == true;
                animation.PerspectiveYawMax = PerspectiveYawBox.Value ?? config.Animation.PerspectiveYawMax;
                animation.PerspectivePitchMax = PerspectivePitchBox.Value ?? config.Animation.PerspectivePitchMax;
                animation.PerspectiveRollMax = PerspectiveRollBox.Value ?? config.Animation.PerspectiveRollMax;
                animation.PerspectiveStrength =
                    (PerspectiveStrengthBox.Value ?? config.Animation.PerspectiveStrength * 100.0) / 100.0;
                animation.PerspectiveDirection = direction;
                animation.FloatAmplitude = FloatAmplitudeBox.Value ?? config.Animation.FloatAmplitude;
                animation.FloatSpeed = FloatSpeedBox.Value ?? config.Animation.FloatSpeed;
                animation.ShakeAmplitude = ShakeAmplitudeBox.Value ?? config.Animation.ShakeAmplitude;
                animation.MotionMode = motionMode;
                animation.GlitchBurst = GlitchBurstSwitch.IsChecked == true;
                animation.GlitchPersistent = GlitchPersistentSwitch.IsChecked == true;
                animation.GlitchIntensity =
                    (GlitchIntensityBox.Value ?? config.Animation.GlitchIntensity * 100.0) / 100.0;
                animation.GlitchIntervalSeconds =
                    GlitchIntervalBox.Value ?? config.Animation.GlitchIntervalSeconds;
            });
        }
        finally
        {
            _applying = false;
        }

        UpdateDependentPanels();
    }

    private void ApplyExitEffects(IReadOnlyCollection<ExitEffect> effects)
    {
        if (effects.Count == 0)
        {
            return;
        }

        _applying = true;
        try
        {
            Config.Update(config =>
            {
                config.Animation.ExitEffects = [.. effects];
                config.Animation.ExitEffect = effects.First();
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
        if (!_loading)
        {
            ApplyFromControls();
        }
    }

    private void OnSelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (!_loading)
        {
            ApplyFromControls();
        }
    }

    private void OnExitModeChanged(object sender, RoutedEventArgs e)
    {
        if (_loading)
        {
            return;
        }

        _randomExitMode = RandomExitModeRadio.IsChecked == true;
        if (!_randomExitMode)
        {
            var selected = SelectedExitEffects();
            if (selected.Count > 0)
            {
                _lastRandomExitEffects = selected;
            }

            var effect = FixedExitEffectBox.SelectedValue is ExitEffect fixedEffect
                ? fixedEffect
                : Config.Current.Animation.ExitEffects.FirstOrDefault();
            ApplyExitEffects([effect]);
        }
        else
        {
            var effects = SelectedExitEffects();
            if (effects.Count < 2)
            {
                effects = _lastRandomExitEffects.Count >= 2
                    ? [.. _lastRandomExitEffects]
                    : [Config.Current.Animation.ExitEffect,
                        Config.Current.Animation.ExitEffect == ExitEffect.Fade
                            ? ExitEffect.Scatter
                            : ExitEffect.Fade];
            }

            _lastRandomExitEffects = [.. effects];
            ApplyExitEffects(effects);
        }

        LoadExitEffects(Config.Current.Animation);
        UpdateExitPanels();
    }

    private void OnFixedExitEffectChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_loading || _randomExitMode)
        {
            return;
        }

        if (FixedExitEffectBox.SelectedValue is ExitEffect effect)
        {
            ApplyExitEffects([effect]);
        }
    }

    private void OnExitEffectsChanged(object sender, RoutedEventArgs e)
    {
        if (_loading || !_randomExitMode)
        {
            return;
        }

        var effects = SelectedExitEffects();
        if (effects.Count < 2)
        {
            var previousEffects = Config.Current.Animation.ExitEffects.Count >= 2
                ? Config.Current.Animation.ExitEffects
                : _lastRandomExitEffects;
            _loading = true;
            try
            {
                foreach (var (toggle, effect) in ExitOptionSwitches())
                {
                    toggle.IsChecked = previousEffects.Contains(effect);
                }
            }
            finally
            {
                _loading = false;
            }

            Notify("随机退场至少需要两种效果；只需一种时请使用固定效果");
            return;
        }

        _lastRandomExitEffects = [.. effects];
        ApplyExitEffects(effects);
    }

    private List<ExitEffect> SelectedExitEffects() => ExitOptionSwitches()
        .Where(option => option.Switch.IsChecked == true)
        .Select(option => option.Effect)
        .ToList();

    private IEnumerable<(CheckBox Switch, ExitEffect Effect)> ExitOptionSwitches()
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

    private void LoadExitEffects(AnimationConfig animation)
    {
        var effects = animation.ExitEffects is { Count: > 0 }
            ? animation.ExitEffects
            : [animation.ExitEffect];
        _randomExitMode = effects.Count > 1;
        if (_randomExitMode)
        {
            _lastRandomExitEffects = [.. effects];
        }

        var checklist = _randomExitMode ? effects : _lastRandomExitEffects;
        var wasLoading = _loading;
        _loading = true;
        try
        {
            FixedExitModeRadio.IsChecked = !_randomExitMode;
            RandomExitModeRadio.IsChecked = _randomExitMode;
            FixedExitEffectBox.SelectedValue = effects[0];
            foreach (var (toggle, effect) in ExitOptionSwitches())
            {
                toggle.IsChecked = checklist.Contains(effect);
            }
        }
        finally
        {
            _loading = wasLoading;
        }

        UpdateExitPanels();
    }

    private void UpdateExitPanels()
    {
        FixedExitPanel.Visibility = _randomExitMode ? Visibility.Collapsed : Visibility.Visible;
        RandomExitPanel.Visibility = _randomExitMode ? Visibility.Visible : Visibility.Collapsed;
    }

    private void UpdateDependentPanels()
    {
        PerspectiveSettingsPanel.Visibility = Perspective3DSwitch.IsChecked == true
            ? Visibility.Visible
            : Visibility.Collapsed;
        MusicReactiveSettingsPanel.Visibility = MusicReactiveSwitch.IsChecked == true
            ? Visibility.Visible
            : Visibility.Collapsed;
        var anyGlitch = GlitchBurstSwitch.IsChecked == true || GlitchPersistentSwitch.IsChecked == true;
        GlitchIntensityRow.IsEnabled = anyGlitch;
        GlitchIntervalRow.IsEnabled = GlitchBurstSwitch.IsChecked == true;
    }
}
