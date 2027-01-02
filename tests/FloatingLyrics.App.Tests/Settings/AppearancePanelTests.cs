using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;
using FloatingLyrics.App.Configuration;
using FloatingLyrics.App.Cover;
using FloatingLyrics.App.Settings;
using FloatingLyrics.App.Settings.Panels;
using FloatingLyrics.Core.Config;
using FloatingLyrics.Core.Cover;
using FloatingLyrics.Core.Materials;
using TextBox = System.Windows.Controls.TextBox;

namespace FloatingLyrics.App.Tests.Settings;

/// <summary>
/// The appearance inspector: it binds to the session, writes through
/// <see cref="SettingsSession.Update"/>, reloads on external changes, disables
/// the dependent rows, and never writes an invalid colour. Every WPF body runs
/// through <see cref="WpfTestHost"/> so the process-wide application and its
/// resources live on one STA thread.
/// </summary>
public class AppearancePanelTests
{
    [StaFact]
    public void Panel_Constructs() => WpfTestHost.Run(() =>
    {
        var panel = new AppearancePanel();

        Assert.Equal("外观", panel.SectionTitle);
    });

    [StaFact]
    public void Layout_UsesCardStyleAndScrollGutter() => WpfTestHost.Run(() =>
    {
        using var fixture = new PanelFixture();

        Assert.Equal(8, fixture.Panel.RootGrid.Margin.Right);
        Assert.Equal(new Thickness(0, 0, 10, 0), fixture.Panel.ScrollHost.Padding);
        Assert.IsType<Style>(fixture.Panel.FindResource("GroupCardStyle"));
    });

    [StaFact]
    public void OutlineDisabled_DisablesColorAndThicknessRowsAndRestores() => WpfTestHost.Run(() =>
    {
        using var fixture = new PanelFixture();

        fixture.Session.Update(config => config.Appearance.OutlineEnabled = false);

        Assert.False(fixture.Panel.OutlineColorRow.IsEnabled);
        Assert.False(fixture.Panel.OutlineThicknessRow.IsEnabled);
        Assert.Equal(0.45, fixture.Panel.OutlineColorRow.Opacity, 3);
        Assert.Equal(Visibility.Visible, fixture.Panel.OutlineColorHint.Visibility);

        fixture.Session.Update(config => config.Appearance.OutlineEnabled = true);

        Assert.True(fixture.Panel.OutlineColorRow.IsEnabled);
        Assert.True(fixture.Panel.OutlineThicknessRow.IsEnabled);
        Assert.Equal(1.0, fixture.Panel.OutlineColorRow.Opacity, 3);
        Assert.Equal(Visibility.Collapsed, fixture.Panel.OutlineColorHint.Visibility);
    });

    [StaFact]
    public void ColorMode_SingleColorDisablesPaletteAndEnablesSingleColor() => WpfTestHost.Run(() =>
    {
        using var fixture = new PanelFixture();

        fixture.Session.Update(config => config.Appearance.ColorMode = ColorMode.SingleColor);

        Assert.False(fixture.Panel.PaletteRow.IsEnabled);
        Assert.True(fixture.Panel.SingleColorRow.IsEnabled);
        Assert.Equal(Visibility.Visible, fixture.Panel.PaletteHint.Visibility);

        fixture.Session.Update(config => config.Appearance.ColorMode = ColorMode.RandomColor);

        Assert.True(fixture.Panel.PaletteRow.IsEnabled);
        Assert.False(fixture.Panel.SingleColorRow.IsEnabled);
        Assert.Equal(Visibility.Visible, fixture.Panel.SingleColorHint.Visibility);
    });

    [StaFact]
    public void FontSizeSlider_UpdatesConfigAndClampsToRange() => WpfTestHost.Run(() =>
    {
        using var fixture = new PanelFixture();

        fixture.Panel.FontSizeSlider.Value = 48;
        Assert.Equal(48, fixture.Config.Current.Appearance.FontSize);

        fixture.Panel.FontSizeBox.Value = 500;
        Assert.Equal(160, fixture.Config.Current.Appearance.FontSize);

        fixture.Panel.FontSizeSlider.Value = -20;
        Assert.Equal(20, fixture.Config.Current.Appearance.FontSize);
    });

    [StaFact]
    public void InvalidHex_DoesNotWriteBackAndShowsError() => WpfTestHost.Run(() =>
    {
        using var fixture = new PanelFixture();
        fixture.Session.Update(config => config.Appearance.ColorMode = ColorMode.SingleColor);
        var before = fixture.Config.Current.Appearance.SingleColor;

        fixture.Panel.SingleColorHex.Text = "zzzzzz";
        RaiseLostKeyboardFocus(fixture.Panel.SingleColorHex);

        Assert.Equal(before, fixture.Config.Current.Appearance.SingleColor);
        Assert.Equal(Visibility.Visible, fixture.Panel.SingleColorError.Visibility);
    });

    [StaFact]
    public void ValidHex_WritesBackAndClearsError() => WpfTestHost.Run(() =>
    {
        using var fixture = new PanelFixture();
        fixture.Session.Update(config => config.Appearance.ColorMode = ColorMode.SingleColor);

        fixture.Panel.SingleColorHex.Text = "12abEF";
        RaiseLostKeyboardFocus(fixture.Panel.SingleColorHex);

        Assert.Equal("#12ABEF", fixture.Config.Current.Appearance.SingleColor);
        Assert.Equal(Visibility.Collapsed, fixture.Panel.SingleColorError.Visibility);
    });

    [StaFact]
    public void ExternalChange_RefreshesControlsWithoutWritingBack() => WpfTestHost.Run(() =>
    {
        using var fixture = new PanelFixture();

        var changed = 0;
        var saving = 0;
        fixture.Session.Changed += _ => changed++;
        fixture.Session.SaveStatusChanged += status =>
        {
            if (status == SaveStatus.Saving)
            {
                saving++;
            }
        };

        // Write through ConfigService directly, the way a hand-edited file or a
        // hot reload would; the panel must mirror it, not fight it.
        fixture.Config.Update(config =>
        {
            config.Appearance.FontSize = 72;
            config.Appearance.OutlineEnabled = false;
        });

        // Exactly one Changed event comes from the external write. A panel
        // write-back would raise a second event and a Saving status.
        Assert.Equal(1, changed);
        Assert.Equal(0, saving);
        Assert.Equal(72, fixture.Panel.FontSizeSlider.Value);
        Assert.False(fixture.Panel.OutlineColorRow.IsEnabled);
        Assert.Equal(72, fixture.Config.Current.Appearance.FontSize);
        Assert.False(fixture.Config.Current.Appearance.OutlineEnabled);
    });

    [StaFact]
    public void ColorModeOptions_ExposeOnlyRendererSupportedModes() => WpfTestHost.Run(() =>
    {
        using var fixture = new PanelFixture();

        var labels = fixture.Panel.ColorModeBox.Items
            .Cast<SettingOption>()
            .Select(option => option.Label)
            .ToArray();

        Assert.Equal(new[] { "单色", "随机彩色" }, labels);
    });

    [StaFact]
    public void VariationModeOff_DisablesRandomAmplitudeRow() => WpfTestHost.Run(() =>
    {
        using var fixture = new PanelFixture();

        fixture.Session.Update(config =>
            config.Appearance.FontSizeVariationMode = FontSizeVariationMode.Off);

        Assert.False(fixture.Panel.VariationRow.IsEnabled);
        Assert.Equal(0.45, fixture.Panel.VariationRow.Opacity, 3);
        Assert.Equal(Visibility.Visible, fixture.Panel.VariationHint.Visibility);

        fixture.Session.Update(config =>
            config.Appearance.FontSizeVariationMode = FontSizeVariationMode.WholeLine);

        Assert.True(fixture.Panel.VariationRow.IsEnabled);
        Assert.Equal(1.0, fixture.Panel.VariationRow.Opacity, 3);
        Assert.Equal(Visibility.Collapsed, fixture.Panel.VariationHint.Visibility);
    });

    [StaFact]
    public void OutlineThickness_KeepsTwoDecimalPlaces() => WpfTestHost.Run(() =>
    {
        using var fixture = new PanelFixture();

        Assert.Equal(2, fixture.Panel.OutlineThicknessBox.DecimalPlaces ?? -1);
        Assert.Equal(0.52, fixture.Panel.OutlineThicknessBox.Value, 3);
    });

    [StaFact]
    public void ColorRows_ExposePreviewButtons() => WpfTestHost.Run(() =>
    {
        using var fixture = new PanelFixture();

        fixture.Config.Update(config => config.Appearance.SingleColor = "#FF0000");

        Assert.NotNull(fixture.Panel.SingleColorPreview);
        Assert.NotNull(fixture.Panel.OutlineColorPreview);
        var brush = Assert.IsType<SolidColorBrush>(fixture.Panel.SingleColorPreview.Background);
        Assert.Equal(Color.FromRgb(0xFF, 0, 0), brush.Color);
    });

    [StaFact]
    public void GlowRow_SliderAndBoxExist_AndMapZeroToHundredToZeroOne() => WpfTestHost.Run(() =>
    {
        using var fixture = new PanelFixture();

        Assert.NotNull(fixture.Panel.GlowSlider);
        Assert.NotNull(fixture.Panel.GlowBox);
        Assert.Equal("光晕强度", AutomationProperties.GetName(fixture.Panel.GlowSlider));

        fixture.Panel.GlowSlider.Value = 50;
        Assert.Equal(0.5, fixture.Config.Current.Appearance.GlowStrength, 6);

        fixture.Panel.GlowBox.Value = 100;
        Assert.Equal(1.0, fixture.Config.Current.Appearance.GlowStrength, 6);

        fixture.Panel.GlowBox.Value = 0;
        Assert.Equal(0, fixture.Config.Current.Appearance.GlowStrength, 6);
    });

    [StaFact]
    public void MaterialOptions_ExposeStandardAcrylicAndFrostedWithHalfStrengthDefault() => WpfTestHost.Run(() =>
    {
        using var fixture = new PanelFixture();

        var labels = fixture.Panel.MaterialBox.Items
            .Cast<SettingOption>()
            .Select(option => option.Label)
            .ToArray();
        Assert.Equal(new[] { "标准", "亚克力", "磨砂" }, labels);
        Assert.Equal(GlyphMaterial.Standard, fixture.Panel.MaterialBox.SelectedValue);
        Assert.Equal(50, fixture.Panel.MaterialStrengthSlider.Value, 6);
        Assert.Equal(50, fixture.Panel.MaterialStrengthBox.Value, 6);
        Assert.Equal("材质强度", AutomationProperties.GetName(fixture.Panel.MaterialStrengthSlider));
    });

    [StaFact]
    public void MaterialSelection_WritesThroughSessionAndTogglesTheStrengthRow() => WpfTestHost.Run(() =>
    {
        using var fixture = new PanelFixture();

        // Standard disables and dims the strength row.
        Assert.False(fixture.Panel.MaterialStrengthRow.IsEnabled);
        Assert.Equal(0.45, fixture.Panel.MaterialStrengthRow.Opacity, 3);

        fixture.Panel.MaterialBox.SelectedValue = GlyphMaterial.Acrylic;

        Assert.Equal(GlyphMaterial.Acrylic, fixture.Config.Current.Appearance.Material);
        Assert.True(fixture.Panel.MaterialStrengthRow.IsEnabled);
        Assert.Equal(1.0, fixture.Panel.MaterialStrengthRow.Opacity, 3);

        fixture.Panel.MaterialBox.SelectedValue = GlyphMaterial.Standard;

        Assert.Equal(GlyphMaterial.Standard, fixture.Config.Current.Appearance.Material);
        Assert.False(fixture.Panel.MaterialStrengthRow.IsEnabled);
    });

    [StaFact]
    public void MaterialSelection_Frosted_WritesThroughSessionAndResetReturnsToStandard() => WpfTestHost.Run(() =>
    {
        using var fixture = new PanelFixture();
        fixture.Session.Update(config =>
        {
            config.Appearance.Material = GlyphMaterial.Acrylic;
            config.Appearance.MaterialStrength = 0.5;
        });

        fixture.Panel.MaterialBox.SelectedValue = GlyphMaterial.Frosted;

        Assert.Equal(GlyphMaterial.Frosted, fixture.Config.Current.Appearance.Material);
        Assert.True(fixture.Panel.MaterialStrengthRow.IsEnabled);
        Assert.Equal(1.0, fixture.Panel.MaterialStrengthRow.Opacity, 3);

        fixture.Panel.MaterialStrengthSlider.Value = 80;
        Assert.Equal(0.8, fixture.Config.Current.Appearance.MaterialStrength, 6);
        fixture.Panel.MaterialBox.SelectedValue = GlyphMaterial.Frosted;
        Assert.Equal(GlyphMaterial.Frosted, fixture.Config.Current.Appearance.Material);

        fixture.Config.Update(config => SettingsScopes.Reset(SettingsScope.Appearance, config));

        Assert.Equal(GlyphMaterial.Standard, fixture.Panel.MaterialBox.SelectedValue);
        Assert.Equal(50, fixture.Panel.MaterialStrengthSlider.Value, 6);
        Assert.Equal(50, fixture.Panel.MaterialStrengthBox.Value, 6);
        Assert.False(fixture.Panel.MaterialStrengthRow.IsEnabled);
    });

    [StaFact]
    public void MaterialStrengthSliderAndBox_LinkAndClampToZeroHundredPercent() => WpfTestHost.Run(() =>
    {
        using var fixture = new PanelFixture();
        fixture.Session.Update(config =>
        {
            config.Appearance.Material = GlyphMaterial.Acrylic;
            config.Appearance.MaterialStrength = 0.5;
        });

        fixture.Panel.MaterialStrengthSlider.Value = 75;
        Assert.Equal(0.75, fixture.Config.Current.Appearance.MaterialStrength, 6);
        Assert.Equal(75, fixture.Panel.MaterialStrengthBox.Value, 6);

        fixture.Panel.MaterialStrengthBox.Value = 30;
        Assert.Equal(0.3, fixture.Config.Current.Appearance.MaterialStrength, 6);
        Assert.Equal(30, fixture.Panel.MaterialStrengthSlider.Value, 6);

        fixture.Panel.MaterialStrengthBox.Value = 500;
        Assert.Equal(1.0, fixture.Config.Current.Appearance.MaterialStrength, 6);

        fixture.Panel.MaterialStrengthBox.Value = -50;
        Assert.Equal(0, fixture.Config.Current.Appearance.MaterialStrength, 6);
    });

    [StaFact]
    public void MaterialFallbackHint_IsShownOnlyForActiveMaterialWhenGlassIsUnavailable() => WpfTestHost.Run(() =>
    {
        // Default capabilities mean "glass unavailable": the panel shows the
        // fallback hint in the 材质 area as soon as a material is active.
        using var fixture = new PanelFixture();

        Assert.Equal(Visibility.Collapsed, fixture.Panel.MaterialFallbackHint.Visibility);
        Assert.Contains("不支持真实玻璃", fixture.Panel.MaterialFallbackHint.Text);

        fixture.Panel.MaterialBox.SelectedValue = GlyphMaterial.Acrylic;
        Assert.Equal(Visibility.Visible, fixture.Panel.MaterialFallbackHint.Visibility);

        fixture.Panel.MaterialBox.SelectedValue = GlyphMaterial.Frosted;
        Assert.Equal(Visibility.Visible, fixture.Panel.MaterialFallbackHint.Visibility);

        // Zero strength resolves to Standard, so nothing falls back.
        fixture.Panel.MaterialStrengthSlider.Value = 0;
        Assert.Equal(Visibility.Collapsed, fixture.Panel.MaterialFallbackHint.Visibility);

        fixture.Panel.MaterialStrengthSlider.Value = 50;
        Assert.Equal(Visibility.Visible, fixture.Panel.MaterialFallbackHint.Visibility);

        // Back to Standard: the hint disappears, the existing controls stay intact.
        fixture.Panel.MaterialBox.SelectedValue = GlyphMaterial.Standard;
        Assert.Equal(Visibility.Collapsed, fixture.Panel.MaterialFallbackHint.Visibility);
        Assert.True(fixture.Panel.MaterialBox.IsEnabled);
        Assert.False(fixture.Panel.MaterialStrengthRow.IsEnabled);
    });

    [StaFact]
    public void MaterialFallbackHint_IsHiddenWhenRealGlassIsAvailable() => WpfTestHost.Run(() =>
    {
        using var fixture = new PanelFixture(materialCapabilities: GlyphMaterialCapabilities.GlassReady);

        fixture.Panel.MaterialBox.SelectedValue = GlyphMaterial.Acrylic;
        Assert.Equal(GlyphMaterial.Acrylic, fixture.Config.Current.Appearance.Material);
        Assert.Equal(Visibility.Collapsed, fixture.Panel.MaterialFallbackHint.Visibility);

        fixture.Panel.MaterialBox.SelectedValue = GlyphMaterial.Frosted;
        Assert.Equal(Visibility.Collapsed, fixture.Panel.MaterialFallbackHint.Visibility);

        // Strength, reset and swatch behaviour are unchanged by the glass path.
        Assert.True(fixture.Panel.MaterialStrengthRow.IsEnabled);
        fixture.Panel.MaterialStrengthSlider.Value = 80;
        Assert.Equal(0.8, fixture.Config.Current.Appearance.MaterialStrength, 6);
    });

    [StaFact]
    public void MaterialFallbackHint_FollowsRuntimeCapabilityChanges() => WpfTestHost.Run(() =>
    {
        // The panel starts with glass available, so an active material shows no
        // hint; when a runtime failure degrades the capabilities the hint
        // appears without reloading the session or touching the controls.
        using var fixture = new PanelFixture(materialCapabilities: GlyphMaterialCapabilities.GlassReady);
        fixture.Panel.MaterialBox.SelectedValue = GlyphMaterial.Acrylic;
        Assert.Equal(GlyphMaterial.Acrylic, fixture.Config.Current.Appearance.Material);
        Assert.Equal(Visibility.Collapsed, fixture.Panel.MaterialFallbackHint.Visibility);

        fixture.Panel.SetMaterialCapabilities(GlyphMaterialCapabilities.Unavailable);

        Assert.Equal(Visibility.Visible, fixture.Panel.MaterialFallbackHint.Visibility);
        Assert.Equal(GlyphMaterial.Acrylic, fixture.Panel.MaterialBox.SelectedValue);
        Assert.Equal(50, fixture.Panel.MaterialStrengthSlider.Value, 6);

        // Recovery hides the hint again for the same active material.
        fixture.Panel.SetMaterialCapabilities(GlyphMaterialCapabilities.GlassReady);
        Assert.Equal(Visibility.Collapsed, fixture.Panel.MaterialFallbackHint.Visibility);
    });

    [StaFact]
    public void MaterialFallbackHint_FollowsExternalReloadAndResetToDefaults() => WpfTestHost.Run(() =>
    {
        using var fixture = new PanelFixture();

        fixture.Config.Update(config =>
        {
            config.Appearance.Material = GlyphMaterial.Frosted;
            config.Appearance.MaterialStrength = 0.7;
        });

        Assert.Equal(Visibility.Visible, fixture.Panel.MaterialFallbackHint.Visibility);

        fixture.Config.Update(config => SettingsScopes.Reset(SettingsScope.Appearance, config));

        Assert.Equal(GlyphMaterial.Standard, fixture.Panel.MaterialBox.SelectedValue);
        Assert.Equal(50, fixture.Panel.MaterialStrengthSlider.Value, 6);
        Assert.Equal(Visibility.Collapsed, fixture.Panel.MaterialFallbackHint.Visibility);
    });

    [StaFact]
    public void ExternalReload_RefreshesMaterialControlsWithoutWritingBack() => WpfTestHost.Run(() =>
    {
        using var fixture = new PanelFixture();
        var changed = 0;
        var saving = 0;
        fixture.Session.Changed += _ => changed++;
        fixture.Session.SaveStatusChanged += status =>
        {
            if (status == SaveStatus.Saving)
            {
                saving++;
            }
        };

        fixture.Config.Update(config =>
        {
            config.Appearance.Material = GlyphMaterial.Acrylic;
            config.Appearance.MaterialStrength = 0.8;
        });

        Assert.Equal(1, changed);
        Assert.Equal(0, saving);
        Assert.Equal(GlyphMaterial.Acrylic, fixture.Panel.MaterialBox.SelectedValue);
        Assert.Equal(80, fixture.Panel.MaterialStrengthSlider.Value, 6);
        Assert.True(fixture.Panel.MaterialStrengthRow.IsEnabled);
    });

    [StaFact]
    public void AppearanceScopeReset_RestoresMaterialControlsToDefaults() => WpfTestHost.Run(() =>
    {
        using var fixture = new PanelFixture();
        fixture.Session.Update(config =>
        {
            config.Appearance.Material = GlyphMaterial.Acrylic;
            config.Appearance.MaterialStrength = 0.9;
        });

        fixture.Config.Update(config => SettingsScopes.Reset(SettingsScope.Appearance, config));

        Assert.Equal(GlyphMaterial.Standard, fixture.Panel.MaterialBox.SelectedValue);
        Assert.Equal(50, fixture.Panel.MaterialStrengthSlider.Value, 6);
        Assert.Equal(50, fixture.Panel.MaterialStrengthBox.Value, 6);
        Assert.False(fixture.Panel.MaterialStrengthRow.IsEnabled);
    });

    [StaFact]
    public void Panel_DoesNotExposeLegacyColorGlowToggle() => WpfTestHost.Run(() =>
    {
        using var fixture = new PanelFixture();

        var labels = CollectPanelTexts(fixture.Panel).ToArray();
        Assert.DoesNotContain(labels, text => text.Contains("彩色光晕"));
    });

    [StaFact]
    public void CoverTintToggle_DefaultsOffAndWritesThroughSession() => WpfTestHost.Run(() =>
    {
        using var fixture = new PanelFixture();

        Assert.False(fixture.Config.Current.Appearance.CoverTint);
        Assert.False(fixture.Panel.CoverTintToggle.IsChecked);
        Assert.Equal("封面取色", AutomationProperties.GetName(fixture.Panel.CoverTintToggle));
        Assert.Equal(Visibility.Collapsed, fixture.Panel.CoverPaletteRow.Visibility);
        Assert.Equal(Visibility.Collapsed, fixture.Panel.CoverTintHint.Visibility);

        fixture.Panel.CoverTintToggle.IsChecked = true;

        Assert.True(fixture.Config.Current.Appearance.CoverTint);
        Assert.Equal(Visibility.Visible, fixture.Panel.CoverPaletteRow.Visibility);
        Assert.Equal(Visibility.Visible, fixture.Panel.CoverTintHint.Visibility);

        fixture.Panel.CoverTintToggle.IsChecked = false;

        Assert.False(fixture.Config.Current.Appearance.CoverTint);
        Assert.Equal(Visibility.Collapsed, fixture.Panel.CoverPaletteRow.Visibility);
        Assert.Equal(Visibility.Collapsed, fixture.Panel.CoverTintHint.Visibility);
    });

    [StaFact]
    public void CoverTintOn_DisablesManualColourRowsAndReplacesModeHints() => WpfTestHost.Run(() =>
    {
        using var fixture = new PanelFixture();
        fixture.Session.Update(config =>
        {
            config.Appearance.ColorMode = ColorMode.SingleColor;
            config.Appearance.Palette = PalettePreset.Custom;
        });

        fixture.Panel.CoverTintToggle.IsChecked = true;

        // Single colour value, palette preset and the custom palette editor are
        // all unavailable while cover tinting drives the colours.
        Assert.False(fixture.Panel.SingleColorRow.IsEnabled);
        Assert.Equal(0.45, fixture.Panel.SingleColorRow.Opacity, 3);
        Assert.False(fixture.Panel.PaletteRow.IsEnabled);
        Assert.Equal(0.45, fixture.Panel.PaletteRow.Opacity, 3);
        Assert.Equal(Visibility.Visible, fixture.Panel.CustomPaletteHost.Visibility);
        Assert.False(fixture.Panel.CustomPaletteHost.IsEnabled);
        Assert.Equal(0.45, fixture.Panel.CustomPaletteHost.Opacity, 3);

        // One dedicated cover-tint hint; the mode-based hints do not compete.
        Assert.Equal(Visibility.Visible, fixture.Panel.CoverTintHint.Visibility);
        Assert.Equal(Visibility.Collapsed, fixture.Panel.SingleColorHint.Visibility);
        Assert.Equal(Visibility.Collapsed, fixture.Panel.PaletteHint.Visibility);

        // Switching the colour mode while cover tint stays on never re-enables
        // the manual rows nor brings the mode hints back.
        fixture.Session.Update(config => config.Appearance.ColorMode = ColorMode.RandomColor);

        Assert.False(fixture.Panel.PaletteRow.IsEnabled);
        Assert.False(fixture.Panel.SingleColorRow.IsEnabled);
        Assert.False(fixture.Panel.CustomPaletteHost.IsEnabled);
        Assert.Equal(Visibility.Visible, fixture.Panel.CoverTintHint.Visibility);
        Assert.Equal(Visibility.Collapsed, fixture.Panel.SingleColorHint.Visibility);
        Assert.Equal(Visibility.Collapsed, fixture.Panel.PaletteHint.Visibility);
    });

    [StaFact]
    public void CoverTintOff_RestoresTheColourModeEnableRules() => WpfTestHost.Run(() =>
    {
        using var fixture = new PanelFixture();
        fixture.Session.Update(config =>
        {
            config.Appearance.ColorMode = ColorMode.SingleColor;
            config.Appearance.Palette = PalettePreset.Custom;
            config.Appearance.CoverTint = true;
        });

        fixture.Panel.CoverTintToggle.IsChecked = false;

        // Back to the single-colour baseline: value row live, palette and its
        // custom editor disabled by the colour mode as before the feature.
        Assert.True(fixture.Panel.SingleColorRow.IsEnabled);
        Assert.Equal(1.0, fixture.Panel.SingleColorRow.Opacity, 3);
        Assert.False(fixture.Panel.PaletteRow.IsEnabled);
        Assert.Equal(0.45, fixture.Panel.PaletteRow.Opacity, 3);
        Assert.Equal(Visibility.Visible, fixture.Panel.CustomPaletteHost.Visibility);
        Assert.False(fixture.Panel.CustomPaletteHost.IsEnabled);
        Assert.Equal(Visibility.Collapsed, fixture.Panel.SingleColorHint.Visibility);
        Assert.Equal(Visibility.Visible, fixture.Panel.PaletteHint.Visibility);
        Assert.Equal(Visibility.Collapsed, fixture.Panel.CoverTintHint.Visibility);
        Assert.Equal(Visibility.Collapsed, fixture.Panel.CoverPaletteRow.Visibility);

        // Random colour: palette row and the custom editor become editable.
        fixture.Session.Update(config => config.Appearance.ColorMode = ColorMode.RandomColor);

        Assert.False(fixture.Panel.SingleColorRow.IsEnabled);
        Assert.True(fixture.Panel.PaletteRow.IsEnabled);
        Assert.Equal(1.0, fixture.Panel.PaletteRow.Opacity, 3);
        Assert.True(fixture.Panel.CustomPaletteHost.IsEnabled);
        Assert.Equal(1.0, fixture.Panel.CustomPaletteHost.Opacity, 3);
        Assert.Equal(Visibility.Visible, fixture.Panel.SingleColorHint.Visibility);
        Assert.Equal(Visibility.Collapsed, fixture.Panel.PaletteHint.Visibility);
    });

    [StaFact]
    public void CoverTintSwatches_FollowTheColourModeAndTheDemoPalette() => WpfTestHost.Run(() =>
    {
        using var fixture = new PanelFixture();
        fixture.Panel.CoverTintToggle.IsChecked = true;

        // Single colour: one swatch, the demo palette primary.
        Assert.Equal(new[] { ToWpf(DemoCoverPalette.Default.Primary) }, SwatchColors(fixture.Panel));

        // Random colour: all five demo colours in palette order.
        fixture.Session.Update(config => config.Appearance.ColorMode = ColorMode.RandomColor);

        Assert.Equal(DemoCoverPalette.Default.Colors.Select(ToWpf), SwatchColors(fixture.Panel));

        fixture.Session.Update(config => config.Appearance.ColorMode = ColorMode.SingleColor);

        Assert.Equal(new[] { ToWpf(DemoCoverPalette.Default.Primary) }, SwatchColors(fixture.Panel));
    });

    [StaFact]
    public void CoverTintSwatches_UseTheInjectedPaletteAndRefreshWhenItChanges() => WpfTestHost.Run(() =>
    {
        var paletteA = CreateCoverPalette(0xE8, 0x5D, 0x3A);
        var paletteB = CreateCoverPalette(0x2F, 0x6F, 0xE0);
        var source = new CoverPaletteSource { Current = paletteA };
        using var fixture = new PanelFixture(source);
        fixture.Session.Update(config =>
        {
            config.Appearance.CoverTint = true;
            config.Appearance.ColorMode = ColorMode.SingleColor;
        });

        Assert.Equal(new[] { ToWpf(paletteA.Primary) }, SwatchColors(fixture.Panel));

        fixture.Session.Update(config => config.Appearance.ColorMode = ColorMode.RandomColor);
        Assert.Equal(paletteA.Colors.Select(ToWpf), SwatchColors(fixture.Panel));

        // A track change raises Changed: the swatches follow the new palette.
        source.Current = paletteB;
        Assert.Equal(paletteB.Colors.Select(ToWpf), SwatchColors(fixture.Panel));

        // No palette available: the swatches fall back to the demo palette.
        source.Current = null;
        Assert.Equal(DemoCoverPalette.Default.Colors.Select(ToWpf), SwatchColors(fixture.Panel));
    });

    [StaFact]
    public void ExternalReload_RefreshesCoverTintControlsAndSwatchesWithoutWritingBack() => WpfTestHost.Run(() =>
    {
        using var fixture = new PanelFixture();
        var changed = 0;
        var saving = 0;
        fixture.Session.Changed += _ => changed++;
        fixture.Session.SaveStatusChanged += status =>
        {
            if (status == SaveStatus.Saving)
            {
                saving++;
            }
        };

        fixture.Config.Update(config =>
        {
            config.Appearance.CoverTint = true;
            config.Appearance.ColorMode = ColorMode.RandomColor;
        });

        Assert.Equal(1, changed);
        Assert.Equal(0, saving);
        Assert.True(fixture.Panel.CoverTintToggle.IsChecked);
        Assert.Equal(Visibility.Visible, fixture.Panel.CoverPaletteRow.Visibility);
        Assert.Equal(DemoCoverPalette.Default.Colors.Select(ToWpf), SwatchColors(fixture.Panel));
        Assert.False(fixture.Panel.PaletteRow.IsEnabled);
        Assert.False(fixture.Panel.SingleColorRow.IsEnabled);
    });

    [StaFact]
    public void AppearanceScopeReset_RestoresCoverTintOffAndManualControls() => WpfTestHost.Run(() =>
    {
        using var fixture = new PanelFixture();
        fixture.Session.Update(config =>
        {
            config.Appearance.CoverTint = true;
            config.Appearance.ColorMode = ColorMode.RandomColor;
        });

        Assert.Equal(Visibility.Visible, fixture.Panel.CoverPaletteRow.Visibility);

        fixture.Config.Update(config => SettingsScopes.Reset(SettingsScope.Appearance, config));

        Assert.False(fixture.Config.Current.Appearance.CoverTint);
        Assert.False(fixture.Panel.CoverTintToggle.IsChecked);
        Assert.Equal(Visibility.Collapsed, fixture.Panel.CoverPaletteRow.Visibility);
        Assert.Equal(Visibility.Collapsed, fixture.Panel.CoverTintHint.Visibility);

        // Defaults are single colour: the value row is live again and the
        // palette row is disabled by the mode rule, not by cover tinting.
        Assert.True(fixture.Panel.SingleColorRow.IsEnabled);
        Assert.Equal(1.0, fixture.Panel.SingleColorRow.Opacity, 3);
        Assert.False(fixture.Panel.PaletteRow.IsEnabled);
        Assert.Equal(Visibility.Visible, fixture.Panel.PaletteHint.Visibility);
        Assert.Equal(Visibility.Collapsed, fixture.Panel.SingleColorHint.Visibility);
    });

    private static Color[] SwatchColors(AppearancePanel panel) =>
        panel.CoverPaletteSwatches.Children
            .OfType<Border>()
            .Select(border => Assert.IsType<SolidColorBrush>(border.Background).Color)
            .ToArray();

    private static Color ToWpf(CoverColor color) => Color.FromRgb(color.Red, color.Green, color.Blue);

    /// <summary>Five distinct opaque colours whose primary is the given RGB.</summary>
    private static CoverPalette CreateCoverPalette(byte red, byte green, byte blue) => new(
        new CoverColor(red, green, blue),
        new CoverColor(0x1F, 0xB8, 0xA6),
        new CoverColor(0xD9, 0x4F, 0xE0),
        new CoverColor(0x7A, 0xC9, 0x43),
        new CoverColor(0xE0, 0xC4, 0x3A));

    private static IEnumerable<string> CollectPanelTexts(DependencyObject root)
    {
        foreach (var node in LogicalTreeHelper.GetChildren(root).OfType<DependencyObject>())
        {
            switch (node)
            {
                case TextBlock textBlock:
                    yield return textBlock.Text;
                    break;
                case HeaderedContentControl headerControl when headerControl.Header is string header:
                    yield return header;
                    break;
                case ContentControl contentControl when contentControl.Content is string content:
                    yield return content;
                    break;
            }

            foreach (var descendant in CollectPanelTexts(node))
            {
                yield return descendant;
            }
        }
    }

    private static void RaiseLostKeyboardFocus(TextBox textBox) =>
        textBox.RaiseEvent(new KeyboardFocusChangedEventArgs(
            Keyboard.PrimaryDevice,
            Environment.TickCount,
            textBox,
            null)
        {
            RoutedEvent = UIElement.LostKeyboardFocusEvent,
        });

    /// <summary>
    /// A real <see cref="ConfigService"/> in a temp directory, a
    /// <see cref="SettingsSession"/> on the test host's dispatcher, and an
    /// initialised panel. Disposing tears all of it down.
    /// </summary>
    private sealed class PanelFixture : IDisposable
    {
        private readonly TempWorkspace _workspace;

        public PanelFixture(
            ICoverPaletteSource? paletteSource = null,
            GlyphMaterialCapabilities? materialCapabilities = null)
        {
            _workspace = new TempWorkspace();
            Config = new ConfigService(
                new ConfigStore(_workspace.ConfigPath),
                Dispatcher.CurrentDispatcher);
            Session = new SettingsSession(Config);
            Panel = new AppearancePanel();
            Panel.Initialize(Session, paletteSource, materialCapabilities);
        }

        public ConfigService Config { get; }

        public SettingsSession Session { get; }

        public AppearancePanel Panel { get; }

        public void Dispose()
        {
            Panel.Dispose();
            Session.Dispose();
            Config.Dispose();
            _workspace.Dispose();
        }
    }

    private sealed class TempWorkspace : IDisposable
    {
        public TempWorkspace()
        {
            Root = Path.Combine(
                Path.GetTempPath(),
                "FloatingLyrics.AppearancePanelTests",
                Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(Root);
            ConfigPath = Path.Combine(Root, "config.json");
        }

        public string Root { get; }

        public string ConfigPath { get; }

        public void Dispose()
        {
            try
            {
                Directory.Delete(Root, recursive: true);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                // A locked temp file must not fail the test.
            }
        }
    }
}
