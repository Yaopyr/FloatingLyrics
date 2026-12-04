using System.Collections.Generic;
using System.Windows;
using System.Windows.Media;
using FloatingLyrics.App.Configuration;
using FloatingLyrics.Core.Config;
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
    private static readonly (string Label, object Value)[] WeightOptions =
    [
        ("极细", "Thin"),
        ("特轻", "ExtraLight"),
        ("细体", "Light"),
        ("常规", "Normal"),
        ("中等", "Medium"),
        ("半粗", "SemiBold"),
        ("粗体", "Bold"),
        ("特粗", "ExtraBold"),
        ("黑体", "Black"),
    ];

    private static readonly (string Label, object Value)[] PaletteOptions =
    [
        ("霓虹", PalettePreset.Neon),
        ("糖果", PalettePreset.Candy),
        ("冷光", PalettePreset.Cool),
        ("暖阳", PalettePreset.Warm),
    ];

    private static readonly (string Label, object Value)[] ColorModeOptions =
    [
        ("单色", ColorMode.SingleColor),
        ("随机彩色", ColorMode.RandomColor),
    ];

    private static readonly (string Label, object Value)[] FontSizeVariationModeOptions =
    [
        ("关闭", FontSizeVariationMode.Off),
        ("整句随机", FontSizeVariationMode.WholeLine),
        ("逐字随机", FontSizeVariationMode.PerCharacter),
    ];

    private static readonly (string Label, object Value)[] SplitModeOptions =
    [
        ("自动", LyricSplitMode.Auto),
        ("按字", LyricSplitMode.Character),
        ("按词", LyricSplitMode.Word),
    ];

    private readonly List<(string Label, object Value)> _fonts = [];
    private readonly List<(string Label, object Value)> _weights = [.. WeightOptions];
    private bool _loading = true;
    private bool _applying;

    public AppearancePage(ConfigService config, Action<string, bool> notify)
        : base(config, notify)
    {
        InitializeComponent();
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
            _fonts.Add((name, name));
        }

        FontRow.Items = _fonts;
    }

    private void LoadOptions()
    {
        WeightRow.Items = _weights;
        ColorModeRow.Items = ColorModeOptions;
        PaletteRow.Items = PaletteOptions;
        FontSizeVariationModeRow.Items = FontSizeVariationModeOptions;
        SplitModeRow.Items = SplitModeOptions;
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

            FontRow.SelectedValue = appearance.FontFamily;
            FontSizeRow.Value = appearance.FontSize;
            WeightRow.SelectedValue = appearance.FontWeight;
            OpacityRow.Value = appearance.Opacity * 100.0;
            ColorModeRow.SelectedValue = appearance.ColorMode;
            PaletteRow.SelectedValue = appearance.Palette;
            SingleColorPicker.SelectedColor = ParseColor(appearance.SingleColor, Colors.White);
            SingleColorPicker.IsEnabled = appearance.ColorMode == ColorMode.SingleColor;
            OutlineEnabledSwitch.IsOn = appearance.OutlineEnabled;
            OutlineColorPicker.SelectedColor = ParseColor(appearance.OutlineColor, Colors.Blue);
            OutlineColorPicker.IsEnabled = appearance.OutlineEnabled;
            OutlineThicknessRow.Value = appearance.OutlineThickness;
            GlowRow.Value = appearance.GlowStrength * 100.0;
            VariationRow.Value = appearance.FontSizeVariation * 100.0;
            FontSizeVariationModeRow.SelectedValue = appearance.FontSizeVariationMode;
            VariationRow.IsEnabled = appearance.FontSizeVariationMode != FontSizeVariationMode.Off;
            SplitModeRow.SelectedValue = lyrics.SplitMode;
            TranslationSwitch.IsOn = lyrics.ShowTranslation;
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

        var fontFamily = FontRow.SelectedValue as string;
        var weight = WeightRow.SelectedValue as string;
        var colorMode = ColorModeRow.SelectedValue;
        var palette = PaletteRow.SelectedValue;
        var splitMode = SplitModeRow.SelectedValue;
        var variationMode = FontSizeVariationModeRow.SelectedValue as FontSizeVariationMode?;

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

                appearance.FontSize = FontSizeRow.Value;
                if (!string.IsNullOrWhiteSpace(weight))
                {
                    appearance.FontWeight = weight;
                }

                appearance.Opacity = OpacityRow.Value / 100.0;
                if (colorMode is ColorMode mode)
                {
                    appearance.ColorMode = mode;
                }

                if (palette is PalettePreset preset)
                {
                    appearance.Palette = preset;
                }

                appearance.SingleColor = ToHex(SingleColorPicker.SelectedColor);
                appearance.OutlineEnabled = OutlineEnabledSwitch.IsOn;
                appearance.OutlineColor = ToHex(OutlineColorPicker.SelectedColor);
                appearance.OutlineThickness = OutlineThicknessRow.Value;
                appearance.GlowStrength = GlowRow.Value / 100.0;
                appearance.FontSizeVariation = VariationRow.Value / 100.0;
                if (variationMode is { } sizeVariationMode)
                {
                    appearance.FontSizeVariationMode = sizeVariationMode;
                }

                if (splitMode is LyricSplitMode split)
                {
                    config.Lyrics.SplitMode = split;
                }

                config.Lyrics.ShowTranslation = TranslationSwitch.IsOn;
            });
        }
        finally
        {
            _applying = false;
        }

        if (variationMode is { } mode)
        {
            VariationRow.IsEnabled = mode != FontSizeVariationMode.Off;
        }

        SingleColorPicker.IsEnabled = colorMode is ColorMode.SingleColor;
        OutlineColorPicker.IsEnabled = OutlineEnabledSwitch.IsOn;
    }

    private void OnSliderChanged(object sender, double e)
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

    private void OnToggleChanged(object sender, RoutedPropertyChangedEventArgs<bool> e)
    {
        if (_loading)
        {
            return;
        }

        ApplyFromControls();
    }

    private void OnColorChanged(object sender, Color e)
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

        _fonts.Insert(0, (fontFamily, fontFamily));
        FontRow.Items = _fonts.ToArray();
    }

    private void EnsureWeightOption(string weight)
    {
        if (_weights.Any(item => Equals(item.Value, weight)))
        {
            return;
        }

        _weights.Add((weight, weight));
        WeightRow.Items = _weights.ToArray();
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
