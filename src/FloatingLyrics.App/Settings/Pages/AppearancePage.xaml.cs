using System.Collections.Generic;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using FloatingLyrics.App.Configuration;
using FloatingLyrics.App.Settings.Controls;
using FloatingLyrics.Core.Config;
using Wpf.Ui.Controls;
using Color = System.Windows.Media.Color;
using ColorConverter = System.Windows.Media.ColorConverter;

namespace FloatingLyrics.App.Settings.Pages;

/// <summary>
/// Appearance settings. Every control change reads all controls, writes them
/// through <see cref="ConfigService.Update"/> and lets the host refresh the
/// overlay. <see cref="_loading"/> suppresses the change handlers while the
/// controls are being populated from the current configuration.
/// </summary>
public partial class AppearancePage : SettingsPageBase
{
    private static readonly SettingOption[] WeightOptions =
    [
        new("极细", "Thin"),
        new("特轻", "ExtraLight"),
        new("细体", "Light"),
        new("常规", "Normal"),
        new("中等", "Medium"),
        new("半粗", "SemiBold"),
        new("粗体", "Bold"),
        new("特粗", "ExtraBold"),
        new("黑体", "Black"),
    ];

    private static readonly SettingOption[] PaletteOptions =
    [
        new("霓虹", PalettePreset.Neon),
        new("糖果", PalettePreset.Candy),
        new("冷光", PalettePreset.Cool),
        new("暖阳", PalettePreset.Warm),
    ];

    private static readonly SettingOption[] ColorModeOptions =
    [
        new("单色", ColorMode.SingleColor),
        new("随机彩色", ColorMode.RandomColor),
    ];

    private static readonly SettingOption[] FontSizeVariationModeOptions =
    [
        new("关闭", FontSizeVariationMode.Off),
        new("整句随机", FontSizeVariationMode.WholeLine),
        new("逐字随机", FontSizeVariationMode.PerCharacter),
    ];

    private static readonly SettingOption[] SplitModeOptions =
    [
        new("自动", LyricSplitMode.Auto),
        new("按字", LyricSplitMode.Character),
        new("按词", LyricSplitMode.Word),
    ];

    private readonly List<SettingOption> _fonts = [];
    private readonly List<SettingOption> _weights = [.. WeightOptions];
    private readonly ColorField _singleColorField;
    private readonly ColorField _outlineColorField;
    private bool _loading = true;
    private bool _applying;

    public AppearancePage(ConfigService config, Action<string, bool> notify)
        : base(config, notify)
    {
        InitializeComponent();

        NumericField.Wire(FontSizeSlider, FontSizeBox);
        FontSizeBox.ValueChanged += (_, _) =>
            OnNumericChanged(FontSizeBox, Config.Current.Appearance.FontSize);
        NumericField.Wire(OpacitySlider, OpacityBox);
        OpacityBox.ValueChanged += (_, _) =>
            OnNumericChanged(OpacityBox, Config.Current.Appearance.Opacity * 100.0);
        NumericField.Wire(OutlineThicknessSlider, OutlineThicknessBox);
        OutlineThicknessBox.ValueChanged += (_, _) =>
            OnNumericChanged(OutlineThicknessBox, Config.Current.Appearance.OutlineThickness);
        NumericField.Wire(GlowSlider, GlowBox);
        GlowBox.ValueChanged += (_, _) =>
            OnNumericChanged(GlowBox, Config.Current.Appearance.GlowStrength * 100.0);
        NumericField.Wire(VariationSlider, VariationBox);
        VariationBox.ValueChanged += (_, _) =>
            OnNumericChanged(VariationBox, Config.Current.Appearance.FontSizeVariation * 100.0);

        _singleColorField = new ColorField(SingleColorHex, SingleColorSwatches, SingleColorError);
        _singleColorField.ColorChanged += OnColorChanged;
        _outlineColorField = new ColorField(OutlineColorHex, OutlineColorSwatches, OutlineColorError);
        _outlineColorField.ColorChanged += OnColorChanged;

        OutlineEnabledSwitch.Checked += OnToggleChanged;
        OutlineEnabledSwitch.Unchecked += OnToggleChanged;
        TranslationSwitch.Checked += OnToggleChanged;
        TranslationSwitch.Unchecked += OnToggleChanged;

        LoadFonts();
        LoadOptions();
        Loaded += OnLoaded;
        Unloaded += OnUnloaded;
        _loading = false;
    }

    protected override string SectionTitle => "外观";

    protected override void ResetScope(AppConfig config) =>
        SettingsResetScopes.ResetAppearance(config);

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

    private void LoadFonts()
    {
        var current = Config.Current.Appearance.FontFamily;
        var names = Fonts.SystemFontFamilies
            .Select(family => family.Source)
            .Where(name => !string.IsNullOrWhiteSpace(name))
            .Distinct(StringComparer.CurrentCultureIgnoreCase)
            .OrderBy(name => name, StringComparer.CurrentCultureIgnoreCase)
            .ToList();

        if (!names.Contains(current, StringComparer.CurrentCultureIgnoreCase))
        {
            names.Insert(0, current);
        }

        foreach (var name in names)
        {
            _fonts.Add(new SettingOption(name, name));
        }

        FontBox.ItemsSource = _fonts.ToArray();
    }

    private void LoadOptions()
    {
        WeightBox.ItemsSource = _weights.ToArray();
        ColorModeBox.ItemsSource = ColorModeOptions;
        PaletteBox.ItemsSource = PaletteOptions;
        FontSizeVariationModeBox.ItemsSource = FontSizeVariationModeOptions;
        SplitModeBox.ItemsSource = SplitModeOptions;
    }

    private void LoadFromConfig()
    {
        var appearance = Config.Current.Appearance;
        var lyrics = Config.Current.Lyrics;

        _loading = true;
        try
        {
            EnsureFontOption(appearance.FontFamily);
            EnsureWeightOption(appearance.FontWeight);

            FontBox.SelectedValue = appearance.FontFamily;
            FontSizeBox.Value = appearance.FontSize;
            FontSizeSlider.Value = appearance.FontSize;
            WeightBox.SelectedValue = appearance.FontWeight;
            OpacityBox.Value = appearance.Opacity * 100.0;
            OpacitySlider.Value = appearance.Opacity * 100.0;
            ColorModeBox.SelectedValue = appearance.ColorMode;
            PaletteBox.SelectedValue = appearance.Palette;
            _singleColorField.SelectedColor = ParseColor(appearance.SingleColor, Colors.White);
            SingleColorPanel.IsEnabled = appearance.ColorMode == ColorMode.SingleColor;
            OutlineEnabledSwitch.IsChecked = appearance.OutlineEnabled;
            _outlineColorField.SelectedColor = ParseColor(appearance.OutlineColor, Colors.Blue);
            OutlineColorPanel.IsEnabled = appearance.OutlineEnabled;
            OutlineThicknessBox.Value = appearance.OutlineThickness;
            OutlineThicknessSlider.Value = appearance.OutlineThickness;
            GlowBox.Value = appearance.GlowStrength * 100.0;
            GlowSlider.Value = appearance.GlowStrength * 100.0;
            FontSizeVariationModeBox.SelectedValue = appearance.FontSizeVariationMode;
            VariationBox.Value = appearance.FontSizeVariation * 100.0;
            VariationSlider.Value = appearance.FontSizeVariation * 100.0;
            var variationEnabled = appearance.FontSizeVariationMode != FontSizeVariationMode.Off;
            VariationSlider.IsEnabled = variationEnabled;
            VariationBox.IsEnabled = variationEnabled;
            SplitModeBox.SelectedValue = lyrics.SplitMode;
            TranslationSwitch.IsChecked = lyrics.ShowTranslation;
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

        var fontFamily = FontBox.SelectedValue as string;
        var weight = WeightBox.SelectedValue as string;
        var colorMode = ColorModeBox.SelectedValue;
        var palette = PaletteBox.SelectedValue;
        var splitMode = SplitModeBox.SelectedValue;
        var variationMode = FontSizeVariationModeBox.SelectedValue as FontSizeVariationMode?;

        _applying = true;
        try
        {
            Config.Update(config =>
            {
                var appearance = config.Appearance;
                if (!string.IsNullOrWhiteSpace(fontFamily))
                {
                    appearance.FontFamily = fontFamily;
                }

                appearance.FontSize = FontSizeBox.Value ?? config.Appearance.FontSize;
                if (!string.IsNullOrWhiteSpace(weight))
                {
                    appearance.FontWeight = weight;
                }

                appearance.Opacity =
                    (OpacityBox.Value ?? config.Appearance.Opacity * 100.0) / 100.0;
                if (colorMode is ColorMode mode)
                {
                    appearance.ColorMode = mode;
                }

                if (palette is PalettePreset preset)
                {
                    appearance.Palette = preset;
                }

                appearance.SingleColor = ToHex(_singleColorField.SelectedColor);
                appearance.OutlineEnabled = OutlineEnabledSwitch.IsChecked == true;
                appearance.OutlineColor = ToHex(_outlineColorField.SelectedColor);
                appearance.OutlineThickness =
                    OutlineThicknessBox.Value ?? config.Appearance.OutlineThickness;
                appearance.GlowStrength =
                    (GlowBox.Value ?? config.Appearance.GlowStrength * 100.0) / 100.0;
                appearance.FontSizeVariation =
                    (VariationBox.Value ?? config.Appearance.FontSizeVariation * 100.0) / 100.0;
                if (variationMode is { } sizeVariationMode)
                {
                    appearance.FontSizeVariationMode = sizeVariationMode;
                }

                if (splitMode is LyricSplitMode split)
                {
                    config.Lyrics.SplitMode = split;
                }

                config.Lyrics.ShowTranslation = TranslationSwitch.IsChecked == true;
            });
        }
        finally
        {
            _applying = false;
        }

        if (variationMode is { } mode)
        {
            var variationEnabled = mode != FontSizeVariationMode.Off;
            VariationSlider.IsEnabled = variationEnabled;
            VariationBox.IsEnabled = variationEnabled;
        }

        SingleColorPanel.IsEnabled = colorMode is ColorMode.SingleColor;
        OutlineColorPanel.IsEnabled = OutlineEnabledSwitch.IsChecked == true;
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
            // range minimum (the old SliderRow restored on empty commits too).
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

    private void OnSelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_loading)
        {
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

    private void OnColorChanged(object? sender, Color e)
    {
        if (_loading)
        {
            return;
        }

        ApplyFromControls();
    }

    private void EnsureFontOption(string fontFamily)
    {
        if (_fonts.Any(item => string.Equals(item.Label, fontFamily, StringComparison.CurrentCultureIgnoreCase)))
        {
            return;
        }

        _fonts.Insert(0, new SettingOption(fontFamily, fontFamily));
        FontBox.ItemsSource = _fonts.ToArray();
    }

    private void EnsureWeightOption(string weight)
    {
        if (_weights.Any(item => Equals(item.Value, weight)))
        {
            return;
        }

        _weights.Add(new SettingOption(weight, weight));
        WeightBox.ItemsSource = _weights.ToArray();
    }

    private static Color ParseColor(string? value, Color fallback)
    {
        if (value is { Length: 7 } && value[0] == '#')
        {
            try
            {
                return (Color)ColorConverter.ConvertFromString(value)!;
            }
            catch (FormatException)
            {
                return fallback;
            }
        }

        return fallback;
    }

    private static string ToHex(Color color) => $"#{color.R:X2}{color.G:X2}{color.B:X2}";
}
