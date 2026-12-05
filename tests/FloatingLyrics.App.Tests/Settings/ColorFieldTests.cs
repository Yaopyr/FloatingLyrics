using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using FloatingLyrics.App.Settings.Controls;

namespace FloatingLyrics.App.Tests.Settings;

public class ColorFieldTests
{
    private static (ColorField Field, TextBox Hex, WrapPanel Swatches, TextBlock Error) Create()
    {
        var hex = new TextBox();
        var swatches = new WrapPanel();
        var error = new TextBlock { Visibility = Visibility.Collapsed };
        return (new ColorField(hex, swatches, error), hex, swatches, error);
    }

    [StaFact]
    public void Presets_HasTwelveEntriesIncludingTheBrandPink()
    {
        Assert.Equal(12, ColorField.Presets.Count);
        Assert.Contains("#FF6B9A", ColorField.Presets);
    }

    [StaFact]
    public void Presets_ComeFromSharedColorPresets()
    {
        Assert.Equal(12, ColorPresets.Hex.Count);
        Assert.Equal(ColorPresets.Hex, ColorField.Presets);
    }

    [StaFact]
    public void ExternalSelectedColor_UpdatesHexWithoutRaising()
    {
        var (field, hex, swatches, _) = Create();
        var raised = false;
        field.ColorChanged += (_, _) => raised = true;

        field.SelectedColor = Colors.Red;

        Assert.Equal("#FF0000", hex.Text);
        Assert.False(raised);
        Assert.Equal(12, swatches.Children.Count);
    }

    [StaFact]
    public void CommitHexText_ParsesAndFormatsAndRaises()
    {
        var (field, hex, _, error) = Create();
        Color? raised = null;
        field.ColorChanged += (_, color) => raised = color;

        hex.Text = "12abEF";
        Assert.True(field.CommitHexText());

        Assert.Equal(Color.FromRgb(0x12, 0xAB, 0xEF), field.SelectedColor);
        Assert.Equal("#12ABEF", hex.Text);
        Assert.Equal(Color.FromRgb(0x12, 0xAB, 0xEF), raised);
        Assert.Equal(Visibility.Collapsed, error.Visibility);
    }

    [StaFact]
    public void CommitHexText_InvalidValueShowsErrorAndKeepsColor()
    {
        var (field, hex, _, error) = Create();
        field.SelectedColor = Colors.White;

        hex.Text = "zzzzzz";
        Assert.False(field.CommitHexText());

        Assert.Equal(Colors.White, field.SelectedColor);
        Assert.Equal(Visibility.Visible, error.Visibility);
    }

    [StaFact]
    public void ApplyPickedColor_RaisesAndUpdatesPreview() => WpfTestHost.Run(() =>
    {
        var hex = new TextBox();
        var swatches = new WrapPanel();
        var error = new TextBlock { Visibility = Visibility.Collapsed };
        var preview = new Button();
        var field = new ColorField(hex, swatches, error, preview);
        Color? raised = null;
        field.ColorChanged += (_, color) => raised = color;

        field.ApplyPickedColor(Color.FromRgb(0x11, 0x22, 0x33));

        Assert.Equal(Color.FromRgb(0x11, 0x22, 0x33), raised);
        Assert.Equal("#112233", hex.Text);
        var brush = Assert.IsType<SolidColorBrush>(preview.Background);
        Assert.Equal(Color.FromRgb(0x11, 0x22, 0x33), brush.Color);
    });
}
