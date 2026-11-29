using System.Collections.ObjectModel;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using FloatingLyrics.App.Configuration;
using FloatingLyrics.Core.Config;
using Color = System.Windows.Media.Color;
using ColorConverter = System.Windows.Media.ColorConverter;
using Brushes = System.Windows.Media.Brushes;
using ComboBox = System.Windows.Controls.ComboBox;
using KeyEventArgs = System.Windows.Input.KeyEventArgs;
using TextBox = System.Windows.Controls.TextBox;
using UserControl = System.Windows.Controls.UserControl;

namespace FloatingLyrics.App.Settings;

/// <summary>
/// Appearance settings. Every control change reads all controls, writes them
/// through <see cref="ConfigService.Update"/> and lets the host refresh the
/// overlay. <see cref="_loading"/> suppresses the change handlers while the
/// controls are being populated from the current configuration.
/// </summary>
public partial class AppearanceTab : UserControl
{
    private static readonly (string Label, string Value)[] WeightOptions =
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

    private static readonly (string Label, PalettePreset Value)[] PaletteOptions =
    [
        ("霓虹", PalettePreset.Neon),
        ("糖果", PalettePreset.Candy),
        ("冷光", PalettePreset.Cool),
        ("暖阳", PalettePreset.Warm),
    ];

    private static readonly (string Label, ColorMode Value)[] ColorModeOptions =
    [
        ("单色", ColorMode.SingleColor),
        ("随机彩色", ColorMode.RandomColor),
    ];

    private static readonly (string Label, LyricSplitMode Value)[] SplitModeOptions =
    [
        ("自动", LyricSplitMode.Auto),
        ("按字", LyricSplitMode.Character),
        ("按词", LyricSplitMode.Word),
    ];

    private static readonly string[] PresetColors =
    [
        "#FFFFFF", "#F2F5F9", "#9AA4B2", "#000000",
        "#FF6B6B", "#FF9E45", "#FFD166", "#9BE564",
        "#4FE3FF", "#6EC6FF", "#6B7CFF", "#B57CFF",
        "#FF5CD6", "#FF8FC7", "#7FE7C4", "#66FFB2",
    ];

    private readonly ConfigService _config;
    private readonly Action _onSaved;
    private readonly ObservableCollection<string> _fonts = [];
    private bool _loading = true;
    private bool _applying;
    private bool _swatchesBuilt;

    public AppearanceTab(ConfigService config, Action onSaved)
    {
        _config = config ?? throw new ArgumentNullException(nameof(config));
        _onSaved = onSaved ?? throw new ArgumentNullException(nameof(onSaved));

        InitializeComponent();
        LoadFonts();
        LoadOptions();
        Loaded += OnLoaded;
        Unloaded += OnUnloaded;
        _loading = false;
    }

    private void OnLoaded(object sender, RoutedEventArgs e)
    {
        _config.Changed += OnConfigChanged;
        if (!_swatchesBuilt)
        {
            _swatchesBuilt = true;
            BuildSwatches(SingleColorSwatches, SingleColorBox);
            BuildSwatches(OutlineColorSwatches, OutlineColorBox);
        }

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

    private void LoadFonts()
    {
        var current = _config.Current.Appearance.FontFamily;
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
            _fonts.Add(name);
        }

        FontCombo.ItemsSource = _fonts;
    }

    private void LoadOptions()
    {
        foreach (var (label, value) in WeightOptions)
        {
            WeightCombo.Items.Add(new ComboBoxItem { Content = label, Tag = value });
        }

        foreach (var (label, value) in ColorModeOptions)
        {
            ColorModeCombo.Items.Add(new ComboBoxItem { Content = label, Tag = value });
        }

        foreach (var (label, value) in PaletteOptions)
        {
            PaletteCombo.Items.Add(new ComboBoxItem { Content = label, Tag = value });
        }

        foreach (var (label, value) in SplitModeOptions)
        {
            SplitModeCombo.Items.Add(new ComboBoxItem { Content = label, Tag = value });
        }
    }

    private void LoadFromConfig()
    {
        var appearance = _config.Current.Appearance;

        _loading = true;
        try
        {
            EnsureFontOption(appearance.FontFamily);
            EnsureWeightOption(appearance.FontWeight);

            FontCombo.SelectedItem = appearance.FontFamily;
            FontSizeSlider.Value = appearance.FontSize;
            SelectByTag(WeightCombo, appearance.FontWeight);
            OpacitySlider.Value = appearance.Opacity;
            SelectByTag(ColorModeCombo, appearance.ColorMode);
            SelectByTag(PaletteCombo, appearance.Palette);
            SingleColorBox.Text = appearance.SingleColor;
            OutlineEnabledCheck.IsChecked = appearance.OutlineEnabled;
            OutlineColorBox.Text = appearance.OutlineColor;
            OutlineThicknessSlider.Value = appearance.OutlineThickness;
            GlowSlider.Value = appearance.GlowStrength;
            VariationSlider.Value = appearance.FontSizeVariation;
            SelectByTag(SplitModeCombo, _config.Current.Lyrics.SplitMode);
            TranslationCheck.IsChecked = _config.Current.Lyrics.ShowTranslation;
        }
        finally
        {
            _loading = false;
        }

        ClearColorMark(SingleColorBox);
        ClearColorMark(OutlineColorBox);
        UpdateValueLabels();
        UpdateColorPreviews();
    }

    private void ApplyFromControls()
    {
        if (_loading || _applying)
        {
            return;
        }

        var fontFamily = FontCombo.SelectedItem as string;
        var weight = SelectedTag(WeightCombo) as string;
        var colorMode = SelectedTag(ColorModeCombo);
        var palette = SelectedTag(PaletteCombo);
        var singleColor = SingleColorBox.Text.Trim();
        var outlineColor = OutlineColorBox.Text.Trim();
        var singleValid = IsHexColor(singleColor);
        var outlineValid = IsHexColor(outlineColor);

        MarkColorBox(SingleColorBox, singleValid);
        MarkColorBox(OutlineColorBox, outlineValid);

        _applying = true;
        try
        {
            _config.Update(config =>
            {
                var appearance = config.Appearance;
                if (!string.IsNullOrWhiteSpace(fontFamily))
                {
                    appearance.FontFamily = fontFamily;
                }

                appearance.FontSize = FontSizeSlider.Value;
                if (!string.IsNullOrWhiteSpace(weight))
                {
                    appearance.FontWeight = weight;
                }

                appearance.Opacity = OpacitySlider.Value;
                if (colorMode is ColorMode mode)
                {
                    appearance.ColorMode = mode;
                }

                if (palette is PalettePreset preset)
                {
                    appearance.Palette = preset;
                }

                if (singleValid)
                {
                    appearance.SingleColor = singleColor;
                }

                appearance.OutlineEnabled = OutlineEnabledCheck.IsChecked == true;
                if (outlineValid)
                {
                    appearance.OutlineColor = outlineColor;
                }

                appearance.OutlineThickness = OutlineThicknessSlider.Value;
                appearance.GlowStrength = GlowSlider.Value;
                appearance.FontSizeVariation = VariationSlider.Value;
                if (SelectedTag(SplitModeCombo) is LyricSplitMode splitMode)
                {
                    config.Lyrics.SplitMode = splitMode;
                }

                config.Lyrics.ShowTranslation = TranslationCheck.IsChecked == true;
            });
        }
        finally
        {
            _applying = false;
        }

        UpdateValueLabels();
        UpdateColorPreviews();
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

    private void OnSelectionChanged(object sender, SelectionChangedEventArgs e)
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

    private void BuildSwatches(WrapPanel panel, TextBox target)
    {
        foreach (var hex in PresetColors)
        {
            if (!TryParseColor(hex, out var color))
            {
                continue;
            }

            var brush = new SolidColorBrush(color);
            brush.Freeze();
            var button = new System.Windows.Controls.Button
            {
                Background = brush,
                Tag = hex,
                ToolTip = hex,
                Style = TryFindResource("ColorSwatchButton") as Style,
            };
            button.Click += (_, _) =>
            {
                target.Text = hex;
                ApplyFromControls();
            };
            panel.Children.Add(button);
        }
    }

    private void OnPickSingleColor(object sender, RoutedEventArgs e) => PickColor(SingleColorBox);

    private void OnPickOutlineColor(object sender, RoutedEventArgs e) => PickColor(OutlineColorBox);

    private void PickColor(TextBox target)
    {
        using var dialog = new System.Windows.Forms.ColorDialog
        {
            FullOpen = true,
            AnyColor = true,
            Color = TryParseColor(target.Text, out var current)
                ? System.Drawing.Color.FromArgb(current.R, current.G, current.B)
                : System.Drawing.Color.White,
        };

        if (dialog.ShowDialog() != System.Windows.Forms.DialogResult.OK)
        {
            return;
        }

        target.Text = $"#{dialog.Color.R:X2}{dialog.Color.G:X2}{dialog.Color.B:X2}";
        ApplyFromControls();
    }

    private void OnColorCommit(object sender, RoutedEventArgs e) => ApplyFromControls();

    private void OnColorKeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key != Key.Enter)
        {
            return;
        }

        ApplyFromControls();
        e.Handled = true;
    }

    private void UpdateValueLabels()
    {
        FontSizeValue.Text = $"{FontSizeSlider.Value:0}";
        OpacityValue.Text = $"{OpacitySlider.Value:P0}";
        OutlineThicknessValue.Text = $"{OutlineThicknessSlider.Value:0.0}";
        GlowValue.Text = $"{GlowSlider.Value:P0}";
        VariationValue.Text = $"{VariationSlider.Value:P0}";
    }

    private void UpdateColorPreviews()
    {
        SingleColorPreview.Background = TryParseColor(SingleColorBox.Text, out var single)
            ? new SolidColorBrush(single)
            : Brushes.Transparent;
        OutlineColorPreview.Background = TryParseColor(OutlineColorBox.Text, out var outline)
            ? new SolidColorBrush(outline)
            : Brushes.Transparent;
    }

    private void EnsureFontOption(string fontFamily)
    {
        if (_fonts.Contains(fontFamily, StringComparer.CurrentCultureIgnoreCase))
        {
            return;
        }

        _fonts.Insert(0, fontFamily);
    }

    private void EnsureWeightOption(string weight)
    {
        if (WeightCombo.Items.OfType<ComboBoxItem>().Any(item => Equals(item.Tag, weight)))
        {
            return;
        }

        WeightCombo.Items.Add(new ComboBoxItem { Content = weight, Tag = weight });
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

        // Keep the configuration value (for example ColorMode.Gradient or a
        // custom palette) untouched when the UI has no matching option.
        combo.SelectedIndex = -1;
    }

    private static object? SelectedTag(ComboBox combo) => (combo.SelectedItem as ComboBoxItem)?.Tag;

    private static bool IsHexColor(string? value) =>
        value is { Length: 7 } && value[0] == '#' && value.Skip(1).All(char.IsAsciiHexDigit);

    private static bool TryParseColor(string? value, out Color color)
    {
        color = Colors.Transparent;
        if (!IsHexColor(value))
        {
            return false;
        }

        try
        {
            color = (Color)ColorConverter.ConvertFromString(value)!;
            return true;
        }
        catch (FormatException)
        {
            return false;
        }
    }

    private static void MarkColorBox(TextBox box, bool valid)
    {
        if (valid)
        {
            box.ClearValue(BorderBrushProperty);
        }
        else
        {
            box.BorderBrush = Brushes.Red;
        }
    }

    private static void ClearColorMark(TextBox box)
    {
        box.ClearValue(BorderBrushProperty);
    }
}
