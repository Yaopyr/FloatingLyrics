namespace FloatingLyrics.Core.Cover;

/// <summary>
/// Extracts a 封面调色板 from decoded cover pixels: five readable, opaque
/// colours with the primary first.
/// <para>
/// The extractor is pure and deterministic: identical pixels always yield the
/// same palette, it uses no randomness, no culture-sensitive formatting and no
/// UI or platform types. Pixels arrive as straight-alpha BGRA32, row-major;
/// fully transparent pixels are ignored and a buffer with no usable opaque
/// pixel returns <c>null</c>.
/// </para>
/// <para>
/// Colours are clustered in OKLab, a perceptually uniform space, so coverage
/// and distance mean the same thing across hues. Each candidate is normalized
/// for legibility: lightness is clamped into a readable mid band, chromatic
/// candidates keep their hue and have their chroma clamped (then gamut-mapped
/// by reducing chroma only), and near-grey pixels fall back to a neutral
/// lightness scale. Extracted colours are deduplicated by perceptual distance;
/// when fewer than five survive, the remaining slots are filled with
/// same-hue lightness/chroma variants of the primary chosen by farthest-point
/// sampling, so a one-colour or greyscale cover still yields five distinct
/// readable colours instead of falling back to manual colours.
/// </para>
/// </summary>
public static class CoverPaletteExtractor
{
    /// <summary>
    /// Pixels with an alpha below this value are treated as transparent. Half
    /// opacity is the cut-off where the cover colour starts to dominate the
    /// composite: anti-aliased fringe and faint shadows below it are mostly
    /// backing, so counting them would only dilute the palette.
    /// </summary>
    public const byte MinOpaqueAlpha = 128;

    // Readability band for chromatic colours, in OKLCH: light enough not to
    // drown on dark wallpapers, dark enough not to wash out on bright ones, and
    // saturated enough to keep a recognizable hue.
    private const double ChromaticLightnessMin = 0.60;
    private const double ChromaticLightnessMax = 0.82;
    private const double ChromaticChromaMin = 0.12;
    private const double ChromaticChromaMax = 0.26;

    // Below this OKLCH chroma a pixel carries no usable hue and joins the
    // neutral scale instead of being boosted into a synthetic colour.
    private const double NeutralChromaThreshold = 0.05;

    // Readability band for neutral greys.
    private const double NeutralLightnessMin = 0.58;
    private const double NeutralLightnessMax = 0.86;

    // Perceptual OKLab distance an extracted candidate needs from every colour
    // already selected before it earns a slot.
    private const double CandidateMinDistance = 0.10;

    // Distance an extracted neutral needs from the neutrals already selected.
    private const double NeutralCandidateMinDistance = 0.06;

    // OKLab quantization grid: 16 lightness bins and 16 bins per opponent axis
    // (a and b in [-0.4, 0.4) at 0.05 steps).
    private const int LightnessBins = 16;
    private const int OpponentBins = 16;
    private const double OpponentBinOrigin = -0.4;
    private const double OpponentBinStep = 0.05;

    // Variant grid: dense enough that farthest-point sampling always finds
    // well-separated same-hue (or neutral) variants inside the readable band.
    private const int VariantSteps = 25;
    private const double VariantChromaSteps = 16;

    /// <summary>
    /// Extracts a palette from <paramref name="bgraPixels"/> (straight-alpha
    /// BGRA32, row-major, at least <c>width * height * 4</c> bytes). Returns
    /// <c>null</c> when the dimensions or buffer are invalid or when the image
    /// has no pixel at or above <see cref="MinOpaqueAlpha"/>.
    /// </summary>
    public static CoverPalette? Extract(ReadOnlySpan<byte> bgraPixels, int width, int height)
    {
        if (width <= 0 || height <= 0)
        {
            return null;
        }

        var pixelCount = (long)width * height;
        if (bgraPixels.Length < pixelCount * 4)
        {
            return null;
        }

        var bins = new Dictionary<int, BinBucket>();
        for (long index = 0; index < pixelCount; index++)
        {
            var offset = (int)(index * 4);
            if (bgraPixels[offset + 3] < MinOpaqueAlpha)
            {
                continue;
            }

            var blue = bgraPixels[offset];
            var green = bgraPixels[offset + 1];
            var red = bgraPixels[offset + 2];
            var lab = SrgbToOklab(red, green, blue);
            var key = BinKey(lab);

            if (bins.TryGetValue(key, out var bucket))
            {
                bucket.Count++;
                bucket.SumL += lab.L;
                bucket.SumA += lab.A;
                bucket.SumB += lab.B;
                bins[key] = bucket;
            }
            else
            {
                bins.Add(key, new BinBucket { Count = 1, SumL = lab.L, SumA = lab.A, SumB = lab.B });
            }
        }

        if (bins.Count == 0)
        {
            return null;
        }

        // Deterministic candidate order: heaviest coverage first, quantized bin
        // key as the tie-break so dictionary iteration order never leaks in.
        var candidates = new List<Candidate>(bins.Count);
        foreach (var pair in bins)
        {
            var bucket = pair.Value;
            var inverse = 1.0 / bucket.Count;
            candidates.Add(new Candidate(
                pair.Key,
                bucket.Count,
                bucket.SumL * inverse,
                bucket.SumA * inverse,
                bucket.SumB * inverse));
        }

        candidates.Sort(static (left, right) =>
        {
            var byWeight = right.Weight.CompareTo(left.Weight);
            return byWeight != 0 ? byWeight : left.Key.CompareTo(right.Key);
        });

        var chromatic = new List<OklabColor>(CoverPalette.ColorCount);
        var neutral = new List<OklabColor>(CoverPalette.ColorCount);
        foreach (var candidate in candidates)
        {
            if (chromatic.Count == CoverPalette.ColorCount)
            {
                break;
            }

            if (Math.Sqrt((candidate.A * candidate.A) + (candidate.B * candidate.B)) >= NeutralChromaThreshold)
            {
                var color = NormalizeChromatic(candidate.L, candidate.A, candidate.B);
                var lab = ToOklab(color);
                if (IsFarEnough(lab, chromatic, CandidateMinDistance))
                {
                    chromatic.Add(new OklabColor(color, lab));
                }
            }
            else if (chromatic.Count == 0)
            {
                // Neutral candidates only matter while no chromatic colour has
                // been found; a colourful cover must not spend slots on greys.
                var color = NormalizeNeutral(candidate.L);
                var lab = ToOklab(color);
                if (IsFarEnough(lab, neutral, NeutralCandidateMinDistance))
                {
                    neutral.Add(new OklabColor(color, lab));
                }
            }
        }

        var selected = chromatic.Count > 0 ? chromatic : neutral;
        var isNeutral = chromatic.Count == 0;

        // Collect until there are five colours: extracted candidates first, then
        // farthest-point variants derived from the primary.
        var variantGrid = BuildVariantGrid(selected, isNeutral);
        while (selected.Count < CoverPalette.ColorCount)
        {
            var bestIndex = -1;
            var bestDistance = -1.0;
            for (var index = 0; index < variantGrid.Count; index++)
            {
                var point = variantGrid[index];
                var nearest = double.MaxValue;
                foreach (var chosen in selected)
                {
                    var distance = Distance(point.Lab, chosen.Lab);
                    if (distance < nearest)
                    {
                        nearest = distance;
                    }
                }

                if (nearest > bestDistance)
                {
                    bestDistance = nearest;
                    bestIndex = index;
                }
            }

            if (bestIndex < 0)
            {
                break;
            }

            selected.Add(variantGrid[bestIndex]);
        }

        if (selected.Count < CoverPalette.ColorCount)
        {
            return null;
        }

        return new CoverPalette(
            selected[0].Color,
            selected[1].Color,
            selected[2].Color,
            selected[3].Color,
            selected[4].Color);
    }

    private static List<OklabColor> BuildVariantGrid(List<OklabColor> selected, bool neutral)
    {
        var grid = new List<OklabColor>(VariantSteps * VariantSteps);
        var seen = new HashSet<CoverColor>();
        foreach (var color in selected)
        {
            seen.Add(color.Color);
        }

        var hue = 0.0;
        if (!neutral)
        {
            var primary = ToOklab(selected[0].Color);
            hue = Math.Atan2(primary.B, primary.A);
        }

        for (var i = 0; i < VariantSteps; i++)
        {
            if (neutral)
            {
                var lightness = NeutralLightnessMin
                    + ((NeutralLightnessMax - NeutralLightnessMin) * i / (VariantSteps - 1));
                var color = NormalizeNeutral(lightness);
                if (seen.Add(color))
                {
                    grid.Add(new OklabColor(color, ToOklab(color)));
                }

                continue;
            }

            var level = ChromaticLightnessMin
                + ((ChromaticLightnessMax - ChromaticLightnessMin) * i / (VariantSteps - 1));
            for (var j = 0; j < VariantChromaSteps; j++)
            {
                var chroma = ChromaticChromaMin
                    + ((ChromaticChromaMax - ChromaticChromaMin) * j / (VariantChromaSteps - 1));
                var color = GamutMappedColor(level, chroma, hue);
                if (seen.Add(color))
                {
                    grid.Add(new OklabColor(color, ToOklab(color)));
                }
            }
        }

        return grid;
    }

    private static bool IsFarEnough(Oklab lab, List<OklabColor> selected, double minDistance)
    {
        foreach (var chosen in selected)
        {
            if (Distance(lab, chosen.Lab) < minDistance)
            {
                return false;
            }
        }

        return true;
    }

    private static int BinKey(Oklab lab)
    {
        var lightnessBin = ClampBin((int)(lab.L * LightnessBins));
        var aBin = ClampBin((int)Math.Floor((lab.A - OpponentBinOrigin) / OpponentBinStep));
        var bBin = ClampBin((int)Math.Floor((lab.B - OpponentBinOrigin) / OpponentBinStep));
        return (lightnessBin << 8) | (aBin << 4) | bBin;

        static int ClampBin(int bin) => bin < 0 ? 0 : bin >= LightnessBins ? LightnessBins - 1 : bin;
    }

    private static CoverColor NormalizeChromatic(double lightness, double a, double b)
    {
        var chroma = Math.Sqrt((a * a) + (b * b));
        var hue = Math.Atan2(b, a);
        var clampedLightness = Math.Clamp(lightness, ChromaticLightnessMin, ChromaticLightnessMax);
        var clampedChroma = Math.Clamp(chroma, ChromaticChromaMin, ChromaticChromaMax);
        return GamutMappedColor(clampedLightness, clampedChroma, hue);
    }

    private static CoverColor NormalizeNeutral(double lightness)
    {
        var clamped = Math.Clamp(lightness, NeutralLightnessMin, NeutralLightnessMax);
        var linear = OklabToLinear(clamped, 0.0, 0.0);
        var value = ToSrgbByte(linear.R);
        return new CoverColor(value, value, value);
    }

    /// <summary>
    /// Converts OKLCH to sRGB, keeping lightness and hue and reducing chroma
    /// only as far as needed to land inside the sRGB gamut.
    /// </summary>
    private static CoverColor GamutMappedColor(double lightness, double chroma, double hueRadians)
    {
        var cosHue = Math.Cos(hueRadians);
        var sinHue = Math.Sin(hueRadians);
        var linear = OklabToLinear(lightness, chroma * cosHue, chroma * sinHue);
        if (!IsInGamut(linear))
        {
            var low = 0.0;
            var high = chroma;
            for (var step = 0; step < 24; step++)
            {
                var middle = (low + high) * 0.5;
                if (IsInGamut(OklabToLinear(lightness, middle * cosHue, middle * sinHue)))
                {
                    low = middle;
                }
                else
                {
                    high = middle;
                }
            }

            linear = OklabToLinear(lightness, low * cosHue, low * sinHue);
        }

        return new CoverColor(
            ToSrgbByte(linear.R),
            ToSrgbByte(linear.G),
            ToSrgbByte(linear.B));
    }

    private static bool IsInGamut(LinearRgb linear) =>
        linear.R >= -1e-7 && linear.R <= 1.0 + 1e-7
        && linear.G >= -1e-7 && linear.G <= 1.0 + 1e-7
        && linear.B >= -1e-7 && linear.B <= 1.0 + 1e-7;

    private static Oklab ToOklab(CoverColor color) => SrgbToOklab(color.Red, color.Green, color.Blue);

    private static Oklab SrgbToOklab(byte red, byte green, byte blue)
    {
        var r = ToLinear(red);
        var g = ToLinear(green);
        var b = ToLinear(blue);

        var l = 0.4122214708 * r + 0.5363325363 * g + 0.0514459929 * b;
        var m = 0.2119034982 * r + 0.6806995451 * g + 0.1073969566 * b;
        var s = 0.0883024619 * r + 0.2817188376 * g + 0.6299787005 * b;

        var lRoot = Math.Cbrt(l);
        var mRoot = Math.Cbrt(m);
        var sRoot = Math.Cbrt(s);

        return new Oklab(
            0.2104542553 * lRoot + 0.7936177850 * mRoot - 0.0040720468 * sRoot,
            1.9779984951 * lRoot - 2.4285922050 * mRoot + 0.4505937099 * sRoot,
            0.0259040371 * lRoot + 0.7827717662 * mRoot - 0.8086757660 * sRoot);
    }

    private static LinearRgb OklabToLinear(double lightness, double a, double b)
    {
        var lRoot = lightness + 0.3963377774 * a + 0.2158037573 * b;
        var mRoot = lightness - 0.1055613458 * a - 0.0638541728 * b;
        var sRoot = lightness - 0.0894841775 * a - 1.2914855480 * b;

        var l = lRoot * lRoot * lRoot;
        var m = mRoot * mRoot * mRoot;
        var s = sRoot * sRoot * sRoot;

        return new LinearRgb(
            4.0767416621 * l - 3.3077115913 * m + 0.2309699292 * s,
            -1.2684380046 * l + 2.6097574011 * m - 0.3413193965 * s,
            -0.0041960863 * l - 0.7034186147 * m + 1.7076147010 * s);
    }

    private static double ToLinear(byte channel)
    {
        var value = channel / 255.0;
        return value <= 0.04045 ? value / 12.92 : Math.Pow((value + 0.055) / 1.055, 2.4);
    }

    private static byte ToSrgbByte(double linear)
    {
        var clamped = linear <= 0.0 ? 0.0 : linear >= 1.0 ? 1.0 : linear;
        var encoded = clamped <= 0.0031308
            ? 12.92 * clamped
            : (1.055 * Math.Pow(clamped, 1.0 / 2.4)) - 0.055;
        var rounded = (int)((encoded * 255.0) + 0.5);
        return (byte)(rounded < 0 ? 0 : rounded > 255 ? 255 : rounded);
    }

    private static double Distance(Oklab first, Oklab second)
    {
        var dl = first.L - second.L;
        var da = first.A - second.A;
        var db = first.B - second.B;
        return Math.Sqrt((dl * dl) + (da * da) + (db * db));
    }

    private struct BinBucket
    {
        public long Count;
        public double SumL;
        public double SumA;
        public double SumB;
    }

    private readonly record struct Oklab(double L, double A, double B);

    private readonly record struct LinearRgb(double R, double G, double B);

    private readonly record struct OklabColor(CoverColor Color, Oklab Lab);

    private readonly record struct Candidate(int Key, long Weight, double L, double A, double B);
}
