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
using FloatingLyrics.App.Settings;
using FloatingLyrics.App.Settings.Panels;
using FloatingLyrics.Core.Config;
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
    public void MaterialOptions_ExposeStandardAndAcrylicWithHalfStrengthDefault() => WpfTestHost.Run(() =>
    {
        using var fixture = new PanelFixture();

        var labels = fixture.Panel.MaterialBox.Items
            .Cast<SettingOption>()
            .Select(option => option.Label)
            .ToArray();
        Assert.Equal(new[] { "标准", "亚克力" }, labels);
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

        public PanelFixture()
        {
            _workspace = new TempWorkspace();
            Config = new ConfigService(
                new ConfigStore(_workspace.ConfigPath),
                Dispatcher.CurrentDispatcher);
            Session = new SettingsSession(Config);
            Panel = new AppearancePanel();
            Panel.Initialize(Session);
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
