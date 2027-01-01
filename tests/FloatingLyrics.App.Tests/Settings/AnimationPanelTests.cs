using System;
using System.IO;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls.Primitives;
using System.Windows.Threading;
using FloatingLyrics.App.Configuration;
using FloatingLyrics.App.Settings;
using FloatingLyrics.App.Settings.Panels;
using FloatingLyrics.Core.Config;

namespace FloatingLyrics.App.Tests.Settings;

/// <summary>
/// The animation inspector: it binds to the session, disables the dependent rows
/// when their parent switch is off, shows every group as an always-visible card,
/// and refuses to clear the last selected exit effect. Every WPF body runs through
/// <see cref="WpfTestHost"/> so the process-wide application and its resources
/// live on one STA thread.
/// </summary>
public class AnimationPanelTests
{
    [StaFact]
    public void Panel_Constructs() => WpfTestHost.Run(() =>
    {
        var panel = new AnimationPanel();

        Assert.Equal("动效", panel.SectionTitle);
    });

    [StaFact]
    public void MusicReactiveOff_DisablesIntensityRowAndRestores() => WpfTestHost.Run(() =>
    {
        using var fixture = new PanelFixture();

        fixture.Session.Update(config => config.Animation.MusicReactiveEnabled = false);

        Assert.False(fixture.Panel.MusicReactiveIntensityRow.IsEnabled);
        Assert.Equal(0.45, fixture.Panel.MusicReactiveIntensityRow.Opacity, 3);
        Assert.Equal(Visibility.Visible, fixture.Panel.MusicReactiveIntensityHint.Visibility);

        fixture.Session.Update(config => config.Animation.MusicReactiveEnabled = true);

        Assert.True(fixture.Panel.MusicReactiveIntensityRow.IsEnabled);
        Assert.Equal(1.0, fixture.Panel.MusicReactiveIntensityRow.Opacity, 3);
        Assert.Equal(Visibility.Collapsed, fixture.Panel.MusicReactiveIntensityHint.Visibility);
    });

    [StaFact]
    public void PerspectiveParallaxToggle_WritesAndEchoesConfig() => WpfTestHost.Run(() =>
    {
        using var fixture = new PanelFixture();

        var toggle = fixture.Panel.PerspectiveParallaxToggle;
        Assert.Equal("鼠标视差透视", AutomationProperties.GetName(toggle));
        Assert.True(toggle.IsEnabled);
        Assert.False(toggle.IsChecked);

        // User flips the switch on and off: both states reach the config.
        toggle.IsChecked = true;
        Assert.True(fixture.Config.Current.Animation.PerspectiveParallax);

        toggle.IsChecked = false;
        Assert.False(fixture.Config.Current.Animation.PerspectiveParallax);

        // A config change (external reload or another panel) echoes back.
        fixture.Session.Update(config => config.Animation.PerspectiveParallax = true);
        Assert.True(toggle.IsChecked);
    });

    [StaFact]
    public void PerspectiveParallaxAmount_SliderCoversTenToHundredAndFollowsTheParallaxSwitch() => WpfTestHost.Run(() =>
    {
        using var fixture = new PanelFixture();

        var row = fixture.Panel.PerspectiveParallaxAmountRow;
        var slider = fixture.Panel.PerspectiveParallaxAmountSlider;

        Assert.Equal("鼠标视差幅度", AutomationProperties.GetName(slider));
        Assert.Equal(10, slider.Minimum, 3);
        Assert.Equal(100, slider.Maximum, 3);
        Assert.Equal(30, slider.Value, 3);

        // The row only depends on the mouse parallax switch, not on random 3D.
        fixture.Session.Update(config => config.Animation.Perspective3D = true);
        Assert.False(row.IsEnabled);
        Assert.Equal(0.45, row.Opacity, 3);

        fixture.Session.Update(config => config.Animation.PerspectiveParallax = true);
        Assert.True(row.IsEnabled);
        Assert.Equal(1.0, row.Opacity, 3);

        // User edits write the 0.1–1 config value; config changes echo back.
        slider.Value = 65;
        Assert.Equal(0.65, fixture.Config.Current.Animation.PerspectiveParallaxAmount, 9);

        fixture.Session.Update(config => config.Animation.PerspectiveParallaxAmount = 0.8);
        Assert.Equal(80, slider.Value, 9);

        fixture.Session.Update(config => config.Animation.PerspectiveParallax = false);
        Assert.False(row.IsEnabled);
        Assert.Equal(0.45, row.Opacity, 3);
    });

    [StaFact]
    public void ParallaxOnly_KeepsAllFourPerspectiveRowsEnabled() => WpfTestHost.Run(() =>
    {
        using var fixture = new PanelFixture();

        fixture.Session.Update(config =>
        {
            config.Animation.Perspective3D = false;
            config.Animation.PerspectiveParallax = true;
        });

        Assert.True(fixture.Panel.PerspectiveYawRow.IsEnabled);
        Assert.True(fixture.Panel.PerspectivePitchRow.IsEnabled);
        Assert.True(fixture.Panel.PerspectiveRollRow.IsEnabled);
        Assert.True(fixture.Panel.PerspectiveStrengthRow.IsEnabled);
        Assert.True(fixture.Panel.PerspectiveParallaxAmountRow.IsEnabled);
        Assert.Equal(1.0, fixture.Panel.PerspectiveYawRow.Opacity, 3);
        Assert.Equal(1.0, fixture.Panel.PerspectivePitchRow.Opacity, 3);
        Assert.Equal(1.0, fixture.Panel.PerspectiveRollRow.Opacity, 3);
        Assert.Equal(1.0, fixture.Panel.PerspectiveStrengthRow.Opacity, 3);
        Assert.Equal(1.0, fixture.Panel.PerspectiveParallaxAmountRow.Opacity, 3);
        Assert.Equal(Visibility.Collapsed, fixture.Panel.PerspectiveHint.Visibility);
    });

    [StaFact]
    public void BothPerspectiveSwitchesOff_DisableRowsAndNameBothSwitchesInHint() => WpfTestHost.Run(() =>
    {
        using var fixture = new PanelFixture();

        fixture.Session.Update(config =>
        {
            config.Animation.Perspective3D = false;
            config.Animation.PerspectiveParallax = false;
        });

        Assert.False(fixture.Panel.PerspectiveYawRow.IsEnabled);
        Assert.False(fixture.Panel.PerspectivePitchRow.IsEnabled);
        Assert.False(fixture.Panel.PerspectiveRollRow.IsEnabled);
        Assert.False(fixture.Panel.PerspectiveStrengthRow.IsEnabled);
        Assert.False(fixture.Panel.PerspectiveParallaxAmountRow.IsEnabled);
        Assert.Equal(0.45, fixture.Panel.PerspectiveYawRow.Opacity, 3);
        Assert.Equal(0.45, fixture.Panel.PerspectivePitchRow.Opacity, 3);
        Assert.Equal(0.45, fixture.Panel.PerspectiveRollRow.Opacity, 3);
        Assert.Equal(0.45, fixture.Panel.PerspectiveStrengthRow.Opacity, 3);
        Assert.Equal(0.45, fixture.Panel.PerspectiveParallaxAmountRow.Opacity, 3);
        Assert.Equal(Visibility.Visible, fixture.Panel.PerspectiveHint.Visibility);
        Assert.Equal("需开启『3D 透视』或『鼠标视差透视』", fixture.Panel.PerspectiveHint.Text);
        Assert.True(fixture.Panel.Perspective3DToggle.IsEnabled);
        Assert.True(fixture.Panel.PerspectiveParallaxToggle.IsEnabled);

        // Turning either switch back on re-enables every row.
        fixture.Session.Update(config => config.Animation.PerspectiveParallax = true);

        Assert.True(fixture.Panel.PerspectiveYawRow.IsEnabled);
        Assert.True(fixture.Panel.PerspectiveStrengthRow.IsEnabled);
        Assert.True(fixture.Panel.PerspectiveParallaxAmountRow.IsEnabled);
        Assert.Equal(Visibility.Collapsed, fixture.Panel.PerspectiveHint.Visibility);
    });

    [StaFact]
    public void PerspectiveOff_DisablesDependentRowsAndKeepsTheSwitchUsable() => WpfTestHost.Run(() =>
    {
        using var fixture = new PanelFixture();

        fixture.Session.Update(config => config.Animation.Perspective3D = false);

        Assert.False(fixture.Panel.PerspectiveYawRow.IsEnabled);
        Assert.False(fixture.Panel.PerspectivePitchRow.IsEnabled);
        Assert.False(fixture.Panel.PerspectiveRollRow.IsEnabled);
        Assert.False(fixture.Panel.PerspectiveStrengthRow.IsEnabled);
        Assert.Equal(0.45, fixture.Panel.PerspectiveYawRow.Opacity, 3);
        Assert.True(fixture.Panel.Perspective3DToggle.IsEnabled);

        fixture.Session.Update(config => config.Animation.Perspective3D = true);

        Assert.True(fixture.Panel.PerspectiveYawRow.IsEnabled);
        Assert.Equal(1.0, fixture.Panel.PerspectiveYawRow.Opacity, 3);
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
    public void LastSelectedExitEffect_CannotBeUnchecked() => WpfTestHost.Run(() =>
    {
        using var fixture = new PanelFixture();
        fixture.Session.Update(config => config.Animation.ExitEffects = [ExitEffect.Fade]);

        var chip = fixture.Panel.ExitEffectChip(ExitEffect.Fade);
        Assert.True(chip.IsChecked);
        Assert.Equal("至少保留一个退场效果", chip.ToolTip);

        // Simulate the user unchecking the only remaining effect.
        chip.IsChecked = false;
        chip.RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent, chip));

        Assert.True(chip.IsChecked);
        Assert.Equal(new[] { ExitEffect.Fade }, fixture.Config.Current.Animation.ExitEffects);
    });

    [StaFact]
    public void ExitEffectChips_WriteThePositiveSelectionToConfig() => WpfTestHost.Run(() =>
    {
        using var fixture = new PanelFixture();

        // Default selection is Scatter + ReversePerCharacter + Dust.
        var fadeChip = fixture.Panel.ExitEffectChip(ExitEffect.Fade);
        Assert.False(fadeChip.IsChecked);

        fadeChip.IsChecked = true;
        fadeChip.RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent, fadeChip));

        Assert.Contains(ExitEffect.Fade, fixture.Config.Current.Animation.ExitEffects);
        Assert.Equal(
            fixture.Panel.SelectedExitEffects,
            fixture.Config.Current.Animation.ExitEffects);

        // Unchecking one of the remaining selected effects removes it again.
        var scatterChip = fixture.Panel.ExitEffectChip(ExitEffect.Scatter);
        Assert.True(scatterChip.IsChecked);

        scatterChip.IsChecked = false;
        scatterChip.RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent, scatterChip));

        Assert.DoesNotContain(ExitEffect.Scatter, fixture.Config.Current.Animation.ExitEffects);
        Assert.Equal(
            fixture.Panel.SelectedExitEffects,
            fixture.Config.Current.Animation.ExitEffects);
    });

    [StaFact]
    public void EntranceChips_ReflectConfigAndWriteAllThree() => WpfTestHost.Run(() =>
    {
        using var fixture = new PanelFixture();

        Assert.True(fixture.Panel.EntranceEffectChip(EntranceEffect.Elastic).IsChecked);
        Assert.True(fixture.Panel.EntranceEffectChip(EntranceEffect.Rotate).IsChecked);
        Assert.True(fixture.Panel.EntranceEffectChip(EntranceEffect.FlyIn).IsChecked);

        var rotate = fixture.Panel.EntranceEffectChip(EntranceEffect.Rotate);
        rotate.IsChecked = false;
        rotate.RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent, rotate));

        Assert.False(fixture.Config.Current.Animation.Rotate);
        Assert.True(fixture.Config.Current.Animation.Elastic);
        Assert.True(fixture.Config.Current.Animation.FlyIn);
    });

    [StaFact]
    public void EntranceChips_AllowAllOff() => WpfTestHost.Run(() =>
    {
        using var fixture = new PanelFixture();

        foreach (var effect in new[] { EntranceEffect.Elastic, EntranceEffect.Rotate, EntranceEffect.FlyIn })
        {
            var chip = fixture.Panel.EntranceEffectChip(effect);
            chip.IsChecked = false;
            chip.RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent, chip));
        }

        var animation = fixture.Config.Current.Animation;
        Assert.False(animation.Elastic);
        Assert.False(animation.Rotate);
        Assert.False(animation.FlyIn);
    });

    [StaFact]
    public void GlitchChips_ReflectConfigAndWriteSelection() => WpfTestHost.Run(() =>
    {
        using var fixture = new PanelFixture();
        fixture.Session.Update(c => c.Animation.GlitchBurstEffects =
            [GlitchBurstEffect.RgbSplit, GlitchBurstEffect.Slice]);

        Assert.True(fixture.Panel.GlitchBurstChip(GlitchBurstEffect.RgbSplit).IsChecked);
        Assert.False(fixture.Panel.GlitchBurstChip(GlitchBurstEffect.Static).IsChecked);

        var chip = fixture.Panel.GlitchBurstChip(GlitchBurstEffect.Static);
        chip.IsChecked = true;
        chip.RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent, chip));

        Assert.Equal(
            new[] { GlitchBurstEffect.RgbSplit, GlitchBurstEffect.Slice, GlitchBurstEffect.Static },
            fixture.Config.Current.Animation.GlitchBurstEffects);
    });

    [StaFact]
    public void GlitchAllOff_DisablesIntensityAndIntervalRows() => WpfTestHost.Run(() =>
    {
        using var fixture = new PanelFixture();
        fixture.Session.Update(c =>
        {
            c.Animation.GlitchBurstEffects = [];
            c.Animation.GlitchPersistentEffects = [];
        });

        Assert.False(fixture.Panel.GlitchIntensityRow.IsEnabled);
        Assert.False(fixture.Panel.GlitchIntervalRow.IsEnabled);

        fixture.Session.Update(c => c.Animation.GlitchBurstEffects = [GlitchBurstEffect.Slice]);

        Assert.True(fixture.Panel.GlitchIntensityRow.IsEnabled);
        Assert.True(fixture.Panel.GlitchIntervalRow.IsEnabled);
    });

    [StaFact]
    public void JitterRows_UseDescriptiveNamesAndHints()
    {
        using var fixture = new PanelFixture();

        Assert.Equal("字形位置随机偏移", AutomationProperties.GetName(fixture.Panel.JitterPixelsSlider));
        Assert.Equal("字形角度随机倾斜", AutomationProperties.GetName(fixture.Panel.JitterDegreesSlider));
        Assert.Equal("字形位置随机偏移", fixture.Panel.JitterPixelsLabel.Text);
        Assert.Equal("字形角度随机倾斜", fixture.Panel.JitterDegreesLabel.Text);
        Assert.Equal(
            "每句排版时每个字随机偏移一次，生成后固定",
            fixture.Panel.JitterPixelsHint.Text);
        Assert.Equal(
            "每个字随机倾斜一次，生成后固定，不随时间抖动",
            fixture.Panel.JitterDegreesHint.Text);
    }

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
            Panel = new AnimationPanel();
            Panel.Initialize(Session);
        }

        public ConfigService Config { get; }

        public SettingsSession Session { get; }

        public AnimationPanel Panel { get; }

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
                "FloatingLyrics.AnimationPanelTests",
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
