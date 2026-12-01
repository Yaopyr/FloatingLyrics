using System.Windows.Media;
using FloatingLyrics.App.Settings.Controls;

namespace FloatingLyrics.App.Tests.Settings;

/// <summary>
/// Pure RGB/HSV conversion behind the in-app colour picker. Round trips use
/// 8-bit RGB values, so each channel may differ by one after the conversion.
/// </summary>
public class ColorHsvTests
{
    private const double Tolerance = 1e-6;

    [Theory]
    [InlineData(0xFF, 0x00, 0x00, 0.0)]
    [InlineData(0x00, 0xFF, 0x00, 120.0)]
    [InlineData(0x00, 0x00, 0xFF, 240.0)]
    public void FromRgb_Primaries_HaveFullSaturationAndValue(byte red, byte green, byte blue, double hue)
    {
        var hsv = ColorHsv.FromRgb(Color.FromRgb(red, green, blue));

        AssertClose(hue, hsv.Hue);
        AssertClose(1.0, hsv.Saturation);
        AssertClose(1.0, hsv.Value);
    }

    [Theory]
    [InlineData(0xFF, 0xFF, 0x00, 60.0)]
    [InlineData(0x00, 0xFF, 0xFF, 180.0)]
    [InlineData(0xFF, 0x00, 0xFF, 300.0)]
    public void FromRgb_SecondaryColors_MapToTheExpectedHue(byte red, byte green, byte blue, double hue)
    {
        var hsv = ColorHsv.FromRgb(Color.FromRgb(red, green, blue));

        AssertClose(hue, hsv.Hue);
        AssertClose(1.0, hsv.Saturation);
        AssertClose(1.0, hsv.Value);
    }

    [Fact]
    public void FromRgb_WhiteHasZeroSaturationAndFullValue()
    {
        var hsv = ColorHsv.FromRgb(Colors.White);

        AssertClose(0.0, hsv.Saturation);
        AssertClose(1.0, hsv.Value);
    }

    [Fact]
    public void FromRgb_BlackHasZeroSaturationAndValue()
    {
        var hsv = ColorHsv.FromRgb(Colors.Black);

        AssertClose(0.0, hsv.Saturation);
        AssertClose(0.0, hsv.Value);
    }

    [Fact]
    public void FromRgb_GrayHasZeroSaturationAndMidValue()
    {
        var hsv = ColorHsv.FromRgb(Color.FromRgb(128, 128, 128));

        AssertClose(0.0, hsv.Saturation);
        AssertClose(128.0 / 255.0, hsv.Value);
    }

    [Fact]
    public void FromRgb_IgnoresAlpha()
    {
        var translucent = ColorHsv.FromRgb(Color.FromArgb(0x40, 0x12, 0xAB, 0xEF));
        var opaque = ColorHsv.FromRgb(Color.FromRgb(0x12, 0xAB, 0xEF));

        Assert.Equal(opaque, translucent);
    }

    [Theory]
    [InlineData(0xFF, 0x00, 0x00)]
    [InlineData(0x00, 0xFF, 0x00)]
    [InlineData(0x00, 0x00, 0xFF)]
    [InlineData(0xFF, 0xFF, 0xFF)]
    [InlineData(0x00, 0x00, 0x00)]
    [InlineData(0x80, 0x80, 0x80)]
    [InlineData(0x12, 0xAB, 0xEF)]
    [InlineData(0xFF, 0x6B, 0x9A)]
    [InlineData(0x0F, 0x11, 0x15)]
    [InlineData(0xB5, 0x8C, 0xFF)]
    public void RoundTrip_ReturnsTheOriginalColorWithinOneByte(byte red, byte green, byte blue)
    {
        var original = Color.FromRgb(red, green, blue);

        var roundTripped = ColorHsv.ToRgb(ColorHsv.FromRgb(original));

        Assert.InRange(Math.Abs(roundTripped.R - red), 0, 1);
        Assert.InRange(Math.Abs(roundTripped.G - green), 0, 1);
        Assert.InRange(Math.Abs(roundTripped.B - blue), 0, 1);
    }

    [Fact]
    public void ToRgb_Hue360_IsEquivalentToHue0()
    {
        Assert.Equal(ColorHsv.ToRgb(0, 1, 1), ColorHsv.ToRgb(360, 1, 1));
        Assert.Equal(Colors.Red, ColorHsv.ToRgb(360, 1, 1));
    }

    [Theory]
    [InlineData(720.0, 0.0)]
    [InlineData(-360.0, 0.0)]
    [InlineData(-120.0, 240.0)]
    public void ToRgb_WrapsTheHueAroundTheCircle(double hue, double expectedHue)
    {
        Assert.Equal(ColorHsv.ToRgb(expectedHue, 1, 1), ColorHsv.ToRgb(hue, 1, 1));
    }

    [Fact]
    public void ToRgb_ClampsSaturationAndValue()
    {
        Assert.Equal(ColorHsv.ToRgb(120, 1, 1), ColorHsv.ToRgb(120, 2, 5));
        Assert.Equal(Colors.Black, ColorHsv.ToRgb(120, -1, -2));
        Assert.Equal(Colors.White, ColorHsv.ToRgb(120, 0, 2));
    }

    [Fact]
    public void ToRgb_ComponentOverloadMatchesTheStructOverload()
    {
        var hsv = new HsvColor(210, 0.5, 0.8);

        Assert.Equal(ColorHsv.ToRgb(hsv), ColorHsv.ToRgb(hsv.Hue, hsv.Saturation, hsv.Value));
    }

    private static void AssertClose(double expected, double actual)
    {
        Assert.True(
            Math.Abs(expected - actual) <= Tolerance,
            $"Expected {expected} but got {actual}.");
    }
}
