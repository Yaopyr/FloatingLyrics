using System.Windows;
using System.Windows.Controls;
using FloatingLyrics.App.Configuration;
using FloatingLyrics.Core.Config;
using ComboBox = System.Windows.Controls.ComboBox;
using CheckBox = System.Windows.Controls.CheckBox;
using UserControl = System.Windows.Controls.UserControl;

namespace FloatingLyrics.App.Settings;

/// <summary>
/// Animation settings. Controls are populated under <see cref="_loading"/> so
/// loading the config never schedules a save, and any user change writes the
/// complete animation block through <see cref="ConfigService.Update"/>.
/// </summary>
public partial class AnimationTab : UserControl
{
    private static readonly (string Label, PerspectiveDirection Value)[] PerspectiveDirectionOptions =
    [
        ("随机", PerspectiveDirection.Random),
        ("左远右近", PerspectiveDirection.LeftFarRightNear),
        ("右远左近", PerspectiveDirection.RightFarLeftNear),
    ];

    private static readonly (string Label, MotionMode Value)[] MotionModeOptions =
    [
        ("整句", MotionMode.WholeLine),
        ("单字", MotionMode.PerCharacter),
    ];

    private readonly ConfigService _config;
    private readonly Action _onSaved;
    private bool _loading = true;
    private bool _applying;

    public AnimationTab(ConfigService config, Action onSaved)
    {
        _config = config ?? throw new ArgumentNullException(nameof(config));
        _onSaved = onSaved ?? throw new ArgumentNullException(nameof(onSaved));

        InitializeComponent();
        LoadOptions();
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
            ElasticCheck.IsChecked = animation.Elastic;
            RotateCheck.IsChecked = animation.Rotate;
            FlyInCheck.IsChecked = animation.FlyIn;
            ColorGlowCheck.IsChecked = animation.ColorGlow;
            SpeedSlider.Value = animation.SpeedMultiplier;
            JitterPixelsSlider.Value = animation.JitterPixels;
            JitterDegreesSlider.Value = animation.JitterDegrees;
            FadeOutSlider.Value = animation.FadeOutMs;
            Perspective3DCheck.IsChecked = animation.Perspective3D;
            PerspectiveYawSlider.Value = animation.PerspectiveYawMax;
            PerspectivePitchSlider.Value = animation.PerspectivePitchMax;
            PerspectiveRollSlider.Value = animation.PerspectiveRollMax;
            PerspectiveStrengthSlider.Value = animation.PerspectiveStrength * 100.0;
            FloatAmplitudeSlider.Value = animation.FloatAmplitude;
            FloatSpeedSlider.Value = animation.FloatSpeed;
            ShakeAmplitudeSlider.Value = animation.ShakeAmplitude;
            SelectByTag(PerspectiveDirectionCombo, animation.PerspectiveDirection);
            SelectByTag(MotionModeCombo, animation.MotionMode);
            LoadExitEffects(animation);
        }
        finally
        {
            _loading = false;
        }

        UpdateValueLabels();
    }

    private void ApplyFromControls()
    {
        if (_loading || _applying)
        {
            return;
        }

        var exitEffects = ExitOptionChecks()
            .Where(option => option.Check.IsChecked == true)
            .Select(option => option.Effect)
            .ToList();
        if (exitEffects.Count == 0)
        {
            // Keep at least one exit effect selected.
            LoadExitEffects(_config.Current.Animation);
            return;
        }

        _applying = true;
        try
        {
            _config.Update(config =>
            {
                var animation = config.Animation;
                animation.Elastic = ElasticCheck.IsChecked == true;
                animation.Rotate = RotateCheck.IsChecked == true;
                animation.FlyIn = FlyInCheck.IsChecked == true;
                animation.ColorGlow = ColorGlowCheck.IsChecked == true;
                animation.SpeedMultiplier = SpeedSlider.Value;
                animation.JitterPixels = JitterPixelsSlider.Value;
                animation.JitterDegrees = JitterDegreesSlider.Value;
                animation.FadeOutMs = (int)Math.Round(FadeOutSlider.Value);
                animation.Perspective3D = Perspective3DCheck.IsChecked == true;
                animation.PerspectiveYawMax = PerspectiveYawSlider.Value;
                animation.PerspectivePitchMax = PerspectivePitchSlider.Value;
                animation.PerspectiveRollMax = PerspectiveRollSlider.Value;
                animation.PerspectiveStrength = PerspectiveStrengthSlider.Value / 100.0;
                animation.FloatAmplitude = FloatAmplitudeSlider.Value;
                animation.FloatSpeed = FloatSpeedSlider.Value;
                animation.ShakeAmplitude = ShakeAmplitudeSlider.Value;
                animation.PerspectiveDirection = SelectedDirection();
                animation.MotionMode = SelectedMotionMode();
                animation.ExitEffects = [.. exitEffects];
                animation.ExitEffect = exitEffects[0];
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

    private void OnSelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_loading)
        {
            return;
        }

        ApplyFromControls();
    }

    private void LoadOptions()
    {
        foreach (var (label, value) in PerspectiveDirectionOptions)
        {
            PerspectiveDirectionCombo.Items.Add(new ComboBoxItem { Content = label, Tag = value });
        }

        foreach (var (label, value) in MotionModeOptions)
        {
            MotionModeCombo.Items.Add(new ComboBoxItem { Content = label, Tag = value });
        }
    }

    private static void SelectByTag(ComboBox combo, object value)
    {
        foreach (var item in combo.Items.OfType<ComboBoxItem>())
        {
            if (Equals(item.Tag, value))
            {
                combo.SelectedItem = item;
                return;
            }
        }

        combo.SelectedIndex = -1;
    }

    private PerspectiveDirection SelectedDirection() =>
        (PerspectiveDirection)((PerspectiveDirectionCombo.SelectedItem as ComboBoxItem)?.Tag
            ?? PerspectiveDirection.Random);

    private MotionMode SelectedMotionMode() =>
        (MotionMode)((MotionModeCombo.SelectedItem as ComboBoxItem)?.Tag
            ?? MotionMode.WholeLine);

    private IEnumerable<(CheckBox Check, ExitEffect Effect)> ExitOptionChecks()
    {
        yield return (ExitFadeCheck, ExitEffect.Fade);
        yield return (ExitScatterCheck, ExitEffect.Scatter);
        yield return (ExitFloatUpCheck, ExitEffect.FloatUp);
        yield return (ExitShrinkCheck, ExitEffect.Shrink);
        yield return (ExitReverseCheck, ExitEffect.ReversePerCharacter);
        yield return (ExitDustCheck, ExitEffect.Dust);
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
            foreach (var (check, effect) in ExitOptionChecks())
            {
                check.IsChecked = effects.Contains(effect);
            }
        }
        finally
        {
            _loading = wasLoading;
        }
    }

    private void UpdateValueLabels()
    {
        SpeedValue.Text = $"{SpeedSlider.Value:0.00}×";
        JitterPixelsValue.Text = $"{JitterPixelsSlider.Value:0.0} px";
        JitterDegreesValue.Text = $"{JitterDegreesSlider.Value:0.0}°";
        FadeOutValue.Text = $"{FadeOutSlider.Value:0} ms";
        PerspectiveYawValue.Text = $"{PerspectiveYawSlider.Value:0}°";
        PerspectivePitchValue.Text = $"{PerspectivePitchSlider.Value:0}°";
        PerspectiveRollValue.Text = $"{PerspectiveRollSlider.Value:0.#}°";
        PerspectiveStrengthValue.Text = $"{PerspectiveStrengthSlider.Value:0}%";
        FloatAmplitudeValue.Text = $"{FloatAmplitudeSlider.Value:0.0} px";
        FloatSpeedValue.Text = $"{FloatSpeedSlider.Value:0.00}×";
        ShakeAmplitudeValue.Text = $"{ShakeAmplitudeSlider.Value:0.0} px";
    }
}
