using FloatingLyrics.Core.Cover;

namespace FloatingLyrics.Core.Tests.Cover;

/// <summary>
/// The Core 封面调色板 extractor: decoded BGRA pixels (straight alpha,
/// row-major) in, five readable opaque colours out with the primary first.
/// Pixels are synthetic so the expected colours are known from the input
/// regions, never from the extractor's own math.
/// </summary>
public class CoverPaletteExtractorTests
{
    private static readonly (byte R, byte G, byte B) Red = (232, 93, 58);
    private static readonly (byte R, byte G, byte B) Teal = (31, 184, 166);
    private static readonly (byte R, byte G, byte B) Green = (122, 201, 67);
    private static readonly (byte R, byte G, byte B) Blue = (58, 130, 232);
    private static readonly (byte R, byte G, byte B) Purple = (160, 100, 232);

    [Fact]
    public void Extract_FiveDistinctRegions_ReturnsOneColourPerRegionInCoverageOrder()
    {
        var image = CreateImage(
            50,
            50,
            (0.40, Red, 255),
            (0.60, Teal, 255),
            (0.75, Blue, 255),
            (0.88, Green, 255),
            (1.00, Purple, 255));

        var palette = CoverPaletteExtractor.Extract(image, 50, 50);

        Assert.NotNull(palette);
        var value = palette!.Value;
        Assert.True(IsNear(value.Primary, Red), $"primary was {value.Primary}");
        Assert.True(IsNear(value.Secondary1, Teal), $"secondary1 was {value.Secondary1}");
        Assert.True(IsNear(value.Secondary2, Blue), $"secondary2 was {value.Secondary2}");
        Assert.True(IsNear(value.Secondary3, Green), $"secondary3 was {value.Secondary3}");
        Assert.True(IsNear(value.Secondary4, Purple), $"secondary4 was {value.Secondary4}");
        Assert.Equal(CoverPalette.ColorCount, value.Colors.Distinct().Count());
        foreach (var color in value.Colors)
        {
            AssertChromaticReadable(color);
        }
    }

    [Fact]
    public void Extract_FewerThanFiveColours_FillsWithReadableSameHueVariants()
    {
        var image = CreateImage(40, 40, (0.60, Red, 255), (1.00, Teal, 255));

        var palette = CoverPaletteExtractor.Extract(image, 40, 40);

        Assert.NotNull(palette);
        var value = palette!.Value;
        Assert.True(IsNear(value.Primary, Red), $"primary was {value.Primary}");
        Assert.True(IsNear(value.Secondary1, Teal), $"secondary1 was {value.Secondary1}");

        var primaryHue = Hue(value.Primary);
        for (var index = 2; index < CoverPalette.ColorCount; index++)
        {
            var fill = value[index];
            Assert.True(
                HueDelta(Hue(fill), primaryHue) <= 12,
                $"fill {fill} drifted away from the primary hue {primaryHue:F1}.");
            AssertChromaticReadable(fill);
        }

        AssertDistinct(value);
    }

    [Fact]
    public void Extract_SingleColourCover_StillReturnsFiveReadableDistinctColours()
    {
        var image = CreateImage(32, 32, (1.00, Red, 255));

        var palette = CoverPaletteExtractor.Extract(image, 32, 32);

        Assert.NotNull(palette);
        var value = palette!.Value;
        Assert.True(IsNear(value.Primary, Red), $"primary was {value.Primary}");
        var primaryHue = Hue(value.Primary);
        foreach (var color in value.Colors)
        {
            AssertChromaticReadable(color);
            Assert.True(
                HueDelta(Hue(color), primaryHue) <= 12,
                $"{color} drifted away from the primary hue {primaryHue:F1}.");
        }

        AssertDistinct(value);
    }

    [Fact]
    public void Extract_RepeatedSimilarRegion_IsDeduplicatedBeforeFillingVariants()
    {
        // The second nearly-red region normalizes into the same readable red as
        // the primary, so it must not take an auxiliary slot: the next distinct
        // colour (teal) is the first auxiliary and the rest are red variants.
        var image = CreateImage(
            40,
            40,
            (0.45, Red, 255),
            (0.70, (220, 85, 55), 255),
            (1.00, Teal, 255));

        var palette = CoverPaletteExtractor.Extract(image, 40, 40);

        Assert.NotNull(palette);
        var value = palette!.Value;
        Assert.True(IsNear(value.Primary, Red), $"primary was {value.Primary}");
        Assert.True(IsNear(value.Secondary1, Teal), $"secondary1 was {value.Secondary1}");

        var primaryHue = Hue(value.Primary);
        for (var index = 2; index < CoverPalette.ColorCount; index++)
        {
            var fill = value[index];
            Assert.True(
                HueDelta(Hue(fill), primaryHue) <= 12,
                $"fill {fill} drifted away from the primary hue {primaryHue:F1}.");
        }

        AssertDistinct(value);
    }

    [Fact]
    public void Extract_GreyscaleCover_ReturnsNeutralLightnessScale()
    {
        var image = CreateImage(
            40,
            40,
            (0.50, ((byte)32, (byte)32, (byte)32), 255),
            (0.80, ((byte)144, (byte)144, (byte)144), 255),
            (1.00, ((byte)224, (byte)224, (byte)224), 255));

        var palette = CoverPaletteExtractor.Extract(image, 40, 40);

        Assert.NotNull(palette);
        var value = palette!.Value;
        AssertNeutralScale(value);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(255)]
    public void Extract_BlackOrWhiteCover_ReturnsReadableNeutralScale(byte grey)
    {
        var image = CreateImage(20, 20, (1.00, (grey, grey, grey), 255));

        var palette = CoverPaletteExtractor.Extract(image, 20, 20);

        Assert.NotNull(palette);
        AssertNeutralScale(palette!.Value);
    }

    [Fact]
    public void Extract_AcrossTheHueWheel_AlwaysReturnsFiveReadableDistinctChromaticColours()
    {
        for (var hue = 0; hue < 360; hue += 15)
        {
            var color = HsvToRgb(hue / 360.0, 0.85, 0.72);
            var image = CreateImage(16, 16, (1.00, color, 255));

            var palette = CoverPaletteExtractor.Extract(image, 16, 16);

            Assert.NotNull(palette);
            var value = palette!.Value;
            AssertDistinct(value);
            foreach (var item in value.Colors)
            {
                AssertChromaticReadable(item);
            }
        }
    }

    [Fact]
    public void Extract_AcrossGreyLevels_AlwaysReturnsReadableNeutralScale()
    {
        for (var level = 0; level <= 255; level += 15)
        {
            var grey = (byte)level;
            var image = CreateImage(16, 16, (1.00, (grey, grey, grey), 255));

            var palette = CoverPaletteExtractor.Extract(image, 16, 16);

            Assert.NotNull(palette);
            AssertNeutralScale(palette!.Value);
        }
    }

    [Fact]
    public void Extract_VeryDarkCover_ReturnsNeutralScaleInsteadOfASyntheticHue()
    {
        // Too dark and dull to carry a readable hue: the neutral scale is used.
        var image = CreateImage(16, 16, (1.00, ((byte)38, (byte)21, (byte)4), 255));

        var palette = CoverPaletteExtractor.Extract(image, 16, 16);

        Assert.NotNull(palette);
        AssertNeutralScale(palette!.Value);
    }

    [Fact]
    public void Extract_TransparentPixels_AreIgnored()
    {
        var image = CreateImage(40, 40, (0.50, Red, 0), (1.00, Teal, 255));

        var palette = CoverPaletteExtractor.Extract(image, 40, 40);

        Assert.NotNull(palette);
        var value = palette!.Value;
        Assert.True(IsNear(value.Primary, Teal), $"primary was {value.Primary}");
        var primaryHue = Hue(value.Primary);
        foreach (var color in value.Colors)
        {
            Assert.True(
                HueDelta(Hue(color), primaryHue) <= 15,
                $"{color} leaked the fully transparent red region.");
        }
    }

    [Fact]
    public void Extract_AllTransparent_ReturnsNull()
    {
        var image = CreateImage(20, 20, (1.00, Red, 0));

        Assert.Null(CoverPaletteExtractor.Extract(image, 20, 20));
    }

    [Fact]
    public void Extract_EmptyOrInvalidInput_ReturnsNull()
    {
        Assert.Null(CoverPaletteExtractor.Extract(ReadOnlySpan<byte>.Empty, 0, 0));
        Assert.Null(CoverPaletteExtractor.Extract(ReadOnlySpan<byte>.Empty, 2, 2));
        Assert.Null(CoverPaletteExtractor.Extract(new byte[3], 1, 1));
        Assert.Null(CoverPaletteExtractor.Extract(new byte[4], -1, 1));
        Assert.Null(CoverPaletteExtractor.Extract(new byte[4], 1, 0));
    }

    [Fact]
    public void Extract_IsDeterministicForIdenticalPixels()
    {
        var image = CreateImage(
            24,
            24,
            (0.35, Red, 255),
            (0.55, Teal, 255),
            (0.70, Green, 255),
            (0.85, Blue, 255),
            (1.00, Purple, 255));

        var first = CoverPaletteExtractor.Extract(image, 24, 24);
        var second = CoverPaletteExtractor.Extract(image, 24, 24);
        var copy = (byte[])image.Clone();
        var third = CoverPaletteExtractor.Extract(copy, 24, 24);

        Assert.NotNull(first);
        Assert.Equal(first, second);
        Assert.Equal(first, third);
    }

    [Fact]
    public void Extract_UsesRowMajorBgraOrder()
    {
        // Three pixels in one row: B, G, R, A per pixel. Two red pixels and one
        // teal pixel make red the dominant colour and teal the next distinct one.
        var image = new byte[]
        {
            Red.B, Red.G, Red.R, 255,
            Red.B, Red.G, Red.R, 255,
            Teal.B, Teal.G, Teal.R, 255,
        };

        var palette = CoverPaletteExtractor.Extract(image, 3, 1);

        Assert.NotNull(palette);
        Assert.True(IsNear(palette!.Value.Primary, Red), $"primary was {palette.Value.Primary}");
        Assert.True(IsNear(palette.Value.Secondary1, Teal), $"secondary1 was {palette.Value.Secondary1}");
    }

    private static (byte R, byte G, byte B) HsvToRgb(double hue, double saturation, double value)
    {
        var sector = (hue - Math.Floor(hue)) * 6.0;
        var index = (int)Math.Floor(sector);
        var fraction = sector - index;
        var p = value * (1.0 - saturation);
        var q = value * (1.0 - (saturation * fraction));
        var t = value * (1.0 - (saturation * (1.0 - fraction)));
        var (r, g, b) = index switch
        {
            0 => (value, t, p),
            1 => (q, value, p),
            2 => (p, value, t),
            3 => (p, q, value),
            4 => (t, p, value),
            _ => (value, p, q),
        };

        return (ToByte(r), ToByte(g), ToByte(b));

        static byte ToByte(double channel) => (byte)((int)((channel * 255.0) + 0.5));
    }

    private static byte[] CreateImage(
        int width,
        int height,
        params (double End, (byte R, byte G, byte B) Color, byte Alpha)[] regions)
    {
        var pixels = new byte[width * height * 4];
        var total = width * height;
        var region = 0;
        for (var index = 0; index < total; index++)
        {
            var position = index / (double)total;
            while (region < regions.Length - 1 && position >= regions[region].End)
            {
                region++;
            }

            var (_, count, alpha) = regions[region];
            var offset = index * 4;
            pixels[offset] = count.B;
            pixels[offset + 1] = count.G;
            pixels[offset + 2] = count.R;
            pixels[offset + 3] = alpha;
        }

        return pixels;
    }

    private static bool IsNear(CoverColor actual, (byte R, byte G, byte B) expected, int tolerance = 6) =>
        Math.Abs(actual.Red - expected.R) <= tolerance
        && Math.Abs(actual.Green - expected.G) <= tolerance
        && Math.Abs(actual.Blue - expected.B) <= tolerance;

    private static void AssertChromaticReadable(CoverColor color)
    {
        var max = Math.Max(color.Red, Math.Max(color.Green, color.Blue));
        var min = Math.Min(color.Red, Math.Min(color.Green, color.Blue));
        Assert.True(max >= 0x80, $"{color} is too dark to read.");
        Assert.True(min <= 0xC0, $"{color} is washed out towards white.");
        Assert.True(max - min >= 0x40, $"{color} is too grey to carry a hue.");
    }

    private static void AssertNeutralScale(CoverPalette palette)
    {
        var colors = palette.Colors;
        Assert.Equal(CoverPalette.ColorCount, colors.Distinct().Count());
        var levels = new List<int>(CoverPalette.ColorCount);
        foreach (var color in colors)
        {
            Assert.True(
                color.Red == color.Green && color.Green == color.Blue,
                $"{color} is not neutral on a greyscale cover.");
            Assert.InRange(color.Red, 0x78, 0xD4);
            levels.Add(color.Red);
        }

        levels.Sort();
        for (var index = 1; index < levels.Count; index++)
        {
            Assert.True(
                levels[index] - levels[index - 1] >= 10,
                $"neutral levels {string.Join(", ", levels)} are not distinct enough.");
        }
    }

    private static void AssertDistinct(CoverPalette palette)
    {
        var colors = palette.Colors;
        Assert.Equal(CoverPalette.ColorCount, colors.Distinct().Count());
        for (var i = 0; i < colors.Count; i++)
        {
            for (var j = i + 1; j < colors.Count; j++)
            {
                var distance = Distance(colors[i], colors[j]);
                Assert.True(
                    distance >= 0.04,
                    $"{colors[i]} and {colors[j]} are too close ({distance:F3}).");
            }
        }
    }

    // Standard OKLab (Björn Ottosson) for test-side hue and distance checks; an
    // independent implementation, not a call into the extractor.
    private static (double L, double A, double B) ToOklab(CoverColor color)
    {
        var r = ToLinear(color.Red);
        var g = ToLinear(color.Green);
        var b = ToLinear(color.Blue);
        var l = 0.4122214708 * r + 0.5363325363 * g + 0.0514459929 * b;
        var m = 0.2119034982 * r + 0.6806995451 * g + 0.1073969566 * b;
        var s = 0.0883024619 * r + 0.2817188376 * g + 0.6299787005 * b;
        var lRoot = Math.Cbrt(l);
        var mRoot = Math.Cbrt(m);
        var sRoot = Math.Cbrt(s);
        return (
            0.2104542553 * lRoot + 0.7936177850 * mRoot - 0.0040720468 * sRoot,
            1.9779984951 * lRoot - 2.4285922050 * mRoot + 0.4505937099 * sRoot,
            0.0259040371 * lRoot + 0.7827717662 * mRoot - 0.8086757660 * sRoot);

        static double ToLinear(byte channel)
        {
            var value = channel / 255.0;
            return value <= 0.04045 ? value / 12.92 : Math.Pow((value + 0.055) / 1.055, 2.4);
        }
    }

    private static double Distance(CoverColor first, CoverColor second)
    {
        var a = ToOklab(first);
        var b = ToOklab(second);
        var dl = a.L - b.L;
        var da = a.A - b.A;
        var db = a.B - b.B;
        return Math.Sqrt(dl * dl + da * da + db * db);
    }

    private static double Hue(CoverColor color)
    {
        var lab = ToOklab(color);
        return (Math.Atan2(lab.B, lab.A) * 180.0 / Math.PI + 360.0) % 360.0;
    }

    private static double HueDelta(double first, double second)
    {
        var delta = Math.Abs(first - second) % 360.0;
        return delta > 180.0 ? 360.0 - delta : delta;
    }
}
