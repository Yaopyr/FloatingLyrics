using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using FloatingLyrics.App.Settings.Controls;
using FloatingLyrics.Core.Config;
using Color = System.Windows.Media.Color;
using ComboBox = System.Windows.Controls.ComboBox;
using UserControl = System.Windows.Controls.UserControl;

namespace FloatingLyrics.App.Settings.Panels;

/// <summary>
/// The appearance inspector: font and size, colour, stroke and glow, and the
/// lyric text options from design doc section 7. Every numeric item is a slider
/// plus a HandyControl numeric box plus a unit label; colour items share the
/// <see cref="ColorField"/> control. Writes go through
/// <see cref="SettingsSession.Update"/> so the window's existing
/// <c>Changed</c> handling rebuilds the stage; this control has no second
/// refresh path. An external reload only refreshes the controls.
/// </summary>
public sealed partial class AppearancePanel : UserControl, IDisposable
{
    private const double DisabledOpacity = 0.45;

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

    // Only the two modes the renderer implements (LineStyleFactory special-cases
    // RandomColor; Gradient falls through to single colour and is not offered).
    private static readonly SettingOption[] ColorModeOptions =
    [
        new("单色", ColorMode.SingleColor),
        new("随机彩色", ColorMode.RandomColor),
    ];

    private static readonly SettingOption[] PaletteOptions =
    [
        new("霓虹", PalettePreset.Neon),
        new("糖果", PalettePreset.Candy),
        new("冷光", PalettePreset.Cool),
        new("暖阳", PalettePreset.Warm),
        new("自定义", PalettePreset.Custom),
    ];

    private static readonly SettingOption[] FontSizeVariationModeOptions =
    [
        new("关闭", FontSizeVariationMode.Off),
        new("整句随机", FontSizeVariationMode.WholeLine),
        new("逐字随机", FontSizeVariationMode.PerCharacter),
    ];

    // Only the materials the glyph baker implements; 磨砂 arrives in a later ticket.
    private static readonly SettingOption[] MaterialOptions =
    [
        new("标准", GlyphMaterial.Standard),
        new("亚克力", GlyphMaterial.Acrylic),
    ];

    // Enumerating installed fonts is comparatively expensive and never changes
    // while the process runs, so share one sorted list across panels.
    private static readonly Lazy<IReadOnlyList<string>> SystemFontNames =
        new(EnumerateSystemFonts, LazyThreadSafetyMode.ExecutionAndPublication);

    private readonly List<SettingOption> _fonts = [];
    private readonly List<SettingOption> _weights = [.. WeightOptions];
    private readonly ColorField _singleColorField;
    private readonly ColorField _outlineColorField;
    private readonly PaletteEditorView _paletteEditor;
    private SettingsSession? _session;
    private bool _syncing;
    private bool _disposed;

    public AppearancePanel()
    {
        InitializeComponent();

        NumericRow.Wire(FontSizeSlider, FontSizeBox);
        NumericRow.Wire(OpacitySlider, OpacityBox);
        NumericRow.Wire(OutlineThicknessSlider, OutlineThicknessBox);
        NumericRow.Wire(GlowSlider, GlowBox);
        NumericRow.Wire(MaterialStrengthSlider, MaterialStrengthBox);
        NumericRow.Wire(VariationSlider, VariationBox);

        _singleColorField = new ColorField(
            SingleColorHex,
            SingleColorSwatches,
            SingleColorError,
            SingleColorPreview);
        _singleColorField.ColorChanged += OnSingleColorChanged;
        _outlineColorField = new ColorField(
            OutlineColorHex,
            OutlineColorSwatches,
            OutlineColorError,
            OutlineColorPreview);
        _outlineColorField.ColorChanged += OnOutlineColorChanged;

        _paletteEditor = new PaletteEditorView();
        CustomPaletteHost.Content = _paletteEditor;

        // NumericRow keeps each box and slider in sync, so the slider event
        // covers edits made in either control.
        FontSizeSlider.ValueChanged += OnNumericChanged;
        OpacitySlider.ValueChanged += OnNumericChanged;
        OutlineThicknessSlider.ValueChanged += OnNumericChanged;
        GlowSlider.ValueChanged += OnNumericChanged;
        MaterialStrengthSlider.ValueChanged += OnNumericChanged;
        VariationSlider.ValueChanged += OnNumericChanged;

        FontBox.SelectionChanged += OnSelectionChanged;
        WeightBox.SelectionChanged += OnSelectionChanged;
        ColorModeBox.SelectionChanged += OnSelectionChanged;
        PaletteBox.SelectionChanged += OnSelectionChanged;
        FontSizeVariationModeBox.SelectionChanged += OnSelectionChanged;
        MaterialBox.SelectionChanged += OnSelectionChanged;

        OutlineEnabledToggle.Checked += OnToggleChanged;
        OutlineEnabledToggle.Unchecked += OnToggleChanged;
        TranslationToggle.Checked += OnToggleChanged;
        TranslationToggle.Unchecked += OnToggleChanged;
    }

    /// <summary>Title shown above the panel body.</summary>
    internal string SectionTitle => TitleText.Text;

    /// <summary>Raised when the user asks to restore this scope's defaults.</summary>
    internal event EventHandler? ResetRequested;

    /// <summary>Binds the control to the session and shows the current values.</summary>
    internal void Initialize(SettingsSession session)
    {
        ArgumentNullException.ThrowIfNull(session);

        _session = session;
        _session.Changed += OnSessionChanged;
        _paletteEditor.Initialize(session);

        LoadOptions();
        LoadFonts();
        ApplyConfig(_session.Current);
    }

    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;

        FontSizeSlider.ValueChanged -= OnNumericChanged;
        OpacitySlider.ValueChanged -= OnNumericChanged;
        OutlineThicknessSlider.ValueChanged -= OnNumericChanged;
        GlowSlider.ValueChanged -= OnNumericChanged;
        MaterialStrengthSlider.ValueChanged -= OnNumericChanged;
        VariationSlider.ValueChanged -= OnNumericChanged;

        FontBox.SelectionChanged -= OnSelectionChanged;
        WeightBox.SelectionChanged -= OnSelectionChanged;
        ColorModeBox.SelectionChanged -= OnSelectionChanged;
        PaletteBox.SelectionChanged -= OnSelectionChanged;
        FontSizeVariationModeBox.SelectionChanged -= OnSelectionChanged;
        MaterialBox.SelectionChanged -= OnSelectionChanged;

        OutlineEnabledToggle.Checked -= OnToggleChanged;
        OutlineEnabledToggle.Unchecked -= OnToggleChanged;
        TranslationToggle.Checked -= OnToggleChanged;
        TranslationToggle.Unchecked -= OnToggleChanged;

        _singleColorField.ColorChanged -= OnSingleColorChanged;
        _singleColorField.Dispose();
        _outlineColorField.ColorChanged -= OnOutlineColorChanged;
        _outlineColorField.Dispose();
        _paletteEditor.Dispose();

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

        var appearance = config.Appearance;
        var lyrics = config.Lyrics;

        _syncing = true;
        try
        {
            EnsureFontOption(appearance.FontFamily);
            EnsureWeightOption(appearance.FontWeight);

            FontBox.SelectedValue = appearance.FontFamily;
            FontSizeSlider.Value = Math.Clamp(appearance.FontSize, 20, 160);
            WeightBox.SelectedValue = appearance.FontWeight;
            OpacitySlider.Value = Math.Clamp(appearance.Opacity * 100.0, 20, 100);
            FontSizeVariationModeBox.SelectedValue = appearance.FontSizeVariationMode;
            VariationSlider.Value = Math.Clamp(appearance.FontSizeVariation * 100.0, 0, 30);
            ColorModeBox.SelectedValue = appearance.ColorMode;
            PaletteBox.SelectedValue = appearance.Palette;
            _singleColorField.SelectedColor = ParseColor(appearance.SingleColor, Colors.White);
            OutlineEnabledToggle.IsChecked = appearance.OutlineEnabled;
            _outlineColorField.SelectedColor = ParseColor(appearance.OutlineColor, Colors.Blue);
            OutlineThicknessSlider.Value = Math.Clamp(appearance.OutlineThickness, 0, 5);
            GlowSlider.Value = Math.Clamp(appearance.GlowStrength * 100.0, 0, 100);
            MaterialBox.SelectedValue = Enum.IsDefined(appearance.Material) ? appearance.Material : GlyphMaterial.Standard;
            MaterialStrengthSlider.Value = Math.Clamp(appearance.MaterialStrength * 100.0, 0, 100);
            TranslationToggle.IsChecked = lyrics.ShowTranslation;

            // Apply the enable/disable rules while _syncing is still set: moving
            // focus off a row that an external reload just disabled raises
            // LostKeyboardFocus, and that commit must not write back.
            UpdateEnabledStates(appearance);
        }
        finally
        {
            _syncing = false;
        }
    }

    private void UpdateEnabledStates(AppearanceConfig appearance)
    {
        var outline = appearance.OutlineEnabled;
        SetRowEnabled(OutlineColorRow, outline);
        SetRowEnabled(OutlineThicknessRow, outline);
        OutlineColorHint.Visibility = outline ? Visibility.Collapsed : Visibility.Visible;
        OutlineThicknessHint.Visibility = outline ? Visibility.Collapsed : Visibility.Visible;

        var singleColor = appearance.ColorMode == ColorMode.SingleColor;
        SetRowEnabled(SingleColorRow, singleColor);
        SetRowEnabled(PaletteRow, !singleColor);
        SingleColorHint.Visibility = singleColor ? Visibility.Collapsed : Visibility.Visible;
        PaletteHint.Visibility = singleColor ? Visibility.Visible : Visibility.Collapsed;

        var variation = appearance.FontSizeVariationMode != FontSizeVariationMode.Off;
        SetRowEnabled(VariationRow, variation);
        VariationHint.Visibility = variation ? Visibility.Collapsed : Visibility.Visible;

        // The strength slider only applies to a material other than Standard.
        SetRowEnabled(MaterialStrengthRow, appearance.Material != GlyphMaterial.Standard);

        // The custom palette editor only makes sense while 调色板 = 自定义; like
        // the palette row it is disabled in single-colour mode.
        var customPalette = appearance.Palette == PalettePreset.Custom;
        CustomPaletteHost.Visibility = customPalette ? Visibility.Visible : Visibility.Collapsed;
        SetRowEnabled(CustomPaletteHost, customPalette && !singleColor);
    }

    private static void SetRowEnabled(FrameworkElement row, bool enabled)
    {
        row.IsEnabled = enabled;
        row.Opacity = enabled ? 1.0 : DisabledOpacity;
    }

    private void OnNumericChanged(object sender, RoutedPropertyChangedEventArgs<double> e)
    {
        if (_syncing || _disposed || _session is null)
        {
            return;
        }

        var slider = (Slider)sender;
        if (ReferenceEquals(slider, FontSizeSlider))
        {
            var value = Math.Clamp(slider.Value, 20, 160);
            _session.Update(config => config.Appearance.FontSize = value);
        }
        else if (ReferenceEquals(slider, OpacitySlider))
        {
            var value = Math.Clamp(slider.Value / 100.0, 0.2, 1.0);
            _session.Update(config => config.Appearance.Opacity = value);
        }
        else if (ReferenceEquals(slider, OutlineThicknessSlider))
        {
            var value = Math.Clamp(slider.Value, 0, 5);
            _session.Update(config => config.Appearance.OutlineThickness = value);
        }
        else if (ReferenceEquals(slider, GlowSlider))
        {
            var value = Math.Clamp(slider.Value / 100.0, 0, 1);
            _session.Update(config => config.Appearance.GlowStrength = value);
        }
        else if (ReferenceEquals(slider, VariationSlider))
        {
            var value = Math.Clamp(slider.Value / 100.0, 0, 0.3);
            _session.Update(config => config.Appearance.FontSizeVariation = value);
        }
        else if (ReferenceEquals(slider, MaterialStrengthSlider))
        {
            var value = Math.Clamp(slider.Value / 100.0, 0, 1);
            _session.Update(config => config.Appearance.MaterialStrength = value);
        }
    }

    private void OnSelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_syncing || _disposed || _session is null)
        {
            return;
        }

        var box = (ComboBox)sender;
        if (ReferenceEquals(box, FontBox))
        {
            if (box.SelectedValue is string fontFamily && !string.IsNullOrWhiteSpace(fontFamily))
            {
                _session.Update(config => config.Appearance.FontFamily = fontFamily);
            }
        }
        else if (ReferenceEquals(box, WeightBox))
        {
            if (box.SelectedValue is string weight && !string.IsNullOrWhiteSpace(weight))
            {
                _session.Update(config => config.Appearance.FontWeight = weight);
            }
        }
        else if (ReferenceEquals(box, ColorModeBox))
        {
            if (box.SelectedValue is ColorMode colorMode)
            {
                _session.Update(config => config.Appearance.ColorMode = colorMode);
            }
        }
        else if (ReferenceEquals(box, PaletteBox))
        {
            if (box.SelectedValue is PalettePreset palette)
            {
                _session.Update(config => config.Appearance.Palette = palette);
            }
        }
        else if (ReferenceEquals(box, FontSizeVariationModeBox))
        {
            if (box.SelectedValue is FontSizeVariationMode mode)
            {
                _session.Update(config => config.Appearance.FontSizeVariationMode = mode);
            }
        }
        else if (ReferenceEquals(box, MaterialBox))
        {
            if (box.SelectedValue is GlyphMaterial material)
            {
                _session.Update(config => config.Appearance.Material = material);
            }
        }
    }

    private void OnToggleChanged(object sender, RoutedEventArgs e)
    {
        if (_syncing || _disposed || _session is null)
        {
            return;
        }

        if (ReferenceEquals(sender, OutlineEnabledToggle))
        {
            var value = OutlineEnabledToggle.IsChecked == true;
            _session.Update(config => config.Appearance.OutlineEnabled = value);
        }
        else if (ReferenceEquals(sender, TranslationToggle))
        {
            var value = TranslationToggle.IsChecked == true;
            _session.Update(config => config.Lyrics.ShowTranslation = value);
        }
    }

    private void OnSingleColorChanged(object? sender, Color color)
    {
        if (_syncing || _disposed || _session is null)
        {
            return;
        }

        var hex = ColorHex.ToHex(color);
        if (string.Equals(_session.Current.Appearance.SingleColor, hex, StringComparison.OrdinalIgnoreCase))
        {
            return;
        }

        _session.Update(config => config.Appearance.SingleColor = hex);
    }

    private void OnOutlineColorChanged(object? sender, Color color)
    {
        if (_syncing || _disposed || _session is null)
        {
            return;
        }

        var hex = ColorHex.ToHex(color);
        if (string.Equals(_session.Current.Appearance.OutlineColor, hex, StringComparison.OrdinalIgnoreCase))
        {
            return;
        }

        _session.Update(config => config.Appearance.OutlineColor = hex);
    }

    private void LoadOptions()
    {
        WeightBox.ItemsSource = _weights.ToArray();
        ColorModeBox.ItemsSource = ColorModeOptions;
        PaletteBox.ItemsSource = PaletteOptions;
        FontSizeVariationModeBox.ItemsSource = FontSizeVariationModeOptions;
        MaterialBox.ItemsSource = MaterialOptions;
    }

    private void LoadFonts()
    {
        if (_fonts.Count == 0)
        {
            foreach (var name in SystemFontNames.Value)
            {
                _fonts.Add(new SettingOption(name, name));
            }
        }

        FontBox.ItemsSource = _fonts.ToArray();
    }

    private void EnsureFontOption(string fontFamily)
    {
        if (_fonts.Any(option => string.Equals(option.Label, fontFamily, StringComparison.CurrentCultureIgnoreCase)))
        {
            return;
        }

        _fonts.Insert(0, new SettingOption(fontFamily, fontFamily));
        FontBox.ItemsSource = _fonts.ToArray();
    }

    private void EnsureWeightOption(string weight)
    {
        if (_weights.Any(option => Equals(option.Value, weight)))
        {
            return;
        }

        _weights.Add(new SettingOption(weight, weight));
        WeightBox.ItemsSource = _weights.ToArray();
    }

    private static IReadOnlyList<string> EnumerateSystemFonts() =>
        Fonts.SystemFontFamilies
            .Select(family => family.Source)
            .Where(name => !string.IsNullOrWhiteSpace(name))
            .Distinct(StringComparer.CurrentCultureIgnoreCase)
            .OrderBy(name => name, StringComparer.CurrentCultureIgnoreCase)
            .ToList();

    private static Color ParseColor(string? value, Color fallback) =>
        ColorHex.TryParse(value, out var color) ? color : fallback;

    private void OnResetClick(object sender, RoutedEventArgs e) =>
        ResetRequested?.Invoke(this, EventArgs.Empty);
}
