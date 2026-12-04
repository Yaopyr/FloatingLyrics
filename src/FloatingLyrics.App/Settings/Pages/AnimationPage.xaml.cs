using System.Windows;
using FloatingLyrics.App.Configuration;
using FloatingLyrics.App.Settings.Controls;
using FloatingLyrics.Core.Config;
using UserControl = System.Windows.Controls.UserControl;

namespace FloatingLyrics.App.Settings.Pages;

/// <summary>
/// Animation settings. Controls are populated under <see cref="_loading"/> so
/// loading the config never schedules a save, and any user change writes the
/// complete animation block through <see cref="ConfigService.Update"/>.
/// </summary>
public partial class AnimationPage : UserControl
{
    private static readonly (string Label, object Value)[] PerspectiveDirectionOptions =
    [
        ("随机", PerspectiveDirection.Random),
        ("左远右近", PerspectiveDirection.LeftFarRightNear),
        ("右远左近", PerspectiveDirection.RightFarLeftNear),
    ];

    private static readonly (string Label, object Value)[] MotionModeOptions =
    [
        ("整句", MotionMode.WholeLine),
        ("单字", MotionMode.PerCharacter),
    ];

    private readonly ConfigService _config;
    private readonly Action _onSaved;
    private bool _loading = true;
    private bool _applying;

    public AnimationPage(ConfigService config, Action onSaved)
    {
        _config = config ?? throw new ArgumentNullException(nameof(config));
        _onSaved = onSaved ?? throw new ArgumentNullException(nameof(onSaved));

        InitializeComponent();
        PerspectiveDirectionRow.Items = PerspectiveDirectionOptions;
        MotionModeRow.Items = MotionModeOptions;
        Loaded += OnLoaded;
        Unloaded += OnUnloaded;
        _loading = false;
    }

    private void OnLoaded(object sender, RoutedEventArgs e)
    {
        _config.Changed += OnConfigChanged;
        LoadFromConfig();
    }

    private void OnUnloaded(object sender, RoutedEventArgs e)
    {
        _config.Changed -= OnConfigChanged;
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
        var animation = _config.Current.Animation;

        _loading = true;
        try
        {
            ElasticSwitch.IsOn = animation.Elastic;
            RotateSwitch.IsOn = animation.Rotate;
            FlyInSwitch.IsOn = animation.FlyIn;
            ColorGlowSwitch.IsOn = animation.ColorGlow;
            SpeedRow.Value = animation.SpeedMultiplier;
            JitterPixelsRow.Value = animation.JitterPixels;
            JitterDegreesRow.Value = animation.JitterDegrees;
            FadeOutRow.Value = animation.FadeOutMs;
            MusicReactiveSwitch.IsOn = animation.MusicReactiveEnabled;
            MusicReactiveIntensityRow.Value = animation.MusicReactiveIntensity * 100.0;
            Perspective3DSwitch.IsOn = animation.Perspective3D;
            PerspectiveYawRow.Value = animation.PerspectiveYawMax;
            PerspectivePitchRow.Value = animation.PerspectivePitchMax;
            PerspectiveRollRow.Value = animation.PerspectiveRollMax;
            PerspectiveStrengthRow.Value = animation.PerspectiveStrength * 100.0;
            PerspectiveDirectionRow.SelectedValue = animation.PerspectiveDirection;
            FloatAmplitudeRow.Value = animation.FloatAmplitude;
            FloatSpeedRow.Value = animation.FloatSpeed;
            ShakeAmplitudeRow.Value = animation.ShakeAmplitude;
            MotionModeRow.SelectedValue = animation.MotionMode;
            GlitchBurstSwitch.IsOn = animation.GlitchBurst;
            GlitchPersistentSwitch.IsOn = animation.GlitchPersistent;
            GlitchIntensityRow.Value = animation.GlitchIntensity * 100.0;
            GlitchIntervalRow.Value = animation.GlitchIntervalSeconds;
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
            .Where(option => option.Switch.IsOn)
            .Select(option => option.Effect)
            .ToList();
        if (exitEffects.Count == 0)
        {
            // Keep at least one exit effect selected.
            LoadExitEffects(_config.Current.Animation);
            return;
        }

        var direction = PerspectiveDirectionRow.SelectedValue is PerspectiveDirection selectedDirection
            ? selectedDirection
            : PerspectiveDirection.Random;
        var motionMode = MotionModeRow.SelectedValue is MotionMode selectedMotionMode
            ? selectedMotionMode
            : MotionMode.WholeLine;

        _applying = true;
        try
        {
            _config.Update(config =>
            {
                var animation = config.Animation;
                animation.Elastic = ElasticSwitch.IsOn;
                animation.Rotate = RotateSwitch.IsOn;
                animation.FlyIn = FlyInSwitch.IsOn;
                animation.ColorGlow = ColorGlowSwitch.IsOn;
                animation.SpeedMultiplier = SpeedRow.Value;
                animation.JitterPixels = JitterPixelsRow.Value;
                animation.JitterDegrees = JitterDegreesRow.Value;
                animation.FadeOutMs = (int)Math.Round(FadeOutRow.Value);
                animation.MusicReactiveEnabled = MusicReactiveSwitch.IsOn;
                animation.MusicReactiveIntensity = MusicReactiveIntensityRow.Value / 100.0;
                animation.Perspective3D = Perspective3DSwitch.IsOn;
                animation.PerspectiveYawMax = PerspectiveYawRow.Value;
                animation.PerspectivePitchMax = PerspectivePitchRow.Value;
                animation.PerspectiveRollMax = PerspectiveRollRow.Value;
                animation.PerspectiveStrength = PerspectiveStrengthRow.Value / 100.0;
                animation.PerspectiveDirection = direction;
                animation.FloatAmplitude = FloatAmplitudeRow.Value;
                animation.FloatSpeed = FloatSpeedRow.Value;
                animation.ShakeAmplitude = ShakeAmplitudeRow.Value;
                animation.MotionMode = motionMode;
                animation.GlitchBurst = GlitchBurstSwitch.IsOn;
                animation.GlitchPersistent = GlitchPersistentSwitch.IsOn;
                animation.GlitchIntensity = GlitchIntensityRow.Value / 100.0;
                animation.GlitchIntervalSeconds = GlitchIntervalRow.Value;
                animation.ExitEffects = [.. exitEffects];
                animation.ExitEffect = exitEffects[0];
            });
        }
        finally
        {
            _applying = false;
        }

        UpdateGlitchControlState();
        _onSaved();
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

    private void OnSelectionChanged(object sender, object? e)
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
        var anyGlitch = GlitchBurstSwitch.IsOn || GlitchPersistentSwitch.IsOn;
        GlitchIntensityRow.IsEnabled = anyGlitch;
        GlitchIntervalRow.IsEnabled = GlitchBurstSwitch.IsOn;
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
                toggle.IsOn = effects.Contains(effect);
            }
        }
        finally
        {
            _loading = wasLoading;
        }
    }
}
