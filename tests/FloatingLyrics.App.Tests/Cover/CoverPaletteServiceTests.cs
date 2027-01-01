using System.IO;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using FloatingLyrics.App.Cover;
using FloatingLyrics.Core.Cover;

namespace FloatingLyrics.App.Tests.Cover;

/// <summary>
/// The app cover palette pipeline: decode cover bytes with the shared 96 px
/// short-side policy, extract the Core palette, and cache the result per track
/// fingerprint so repeated playback samples never re-decode or re-extract.
/// </summary>
public class CoverPaletteServiceTests
{
    private static readonly (byte R, byte G, byte B) Red = (232, 93, 58);

    private static readonly CoverPalette PaletteA = new(
        new CoverColor(0xE8, 0x5D, 0x3A),
        new CoverColor(0x1F, 0xB8, 0xA6),
        new CoverColor(0xD9, 0x4F, 0xE0),
        new CoverColor(0x7A, 0xC9, 0x43),
        new CoverColor(0xE0, 0xC4, 0x3A));

    private static readonly CoverPalette PaletteB = new(
        new CoverColor(0x2F, 0x6F, 0xE0),
        new CoverColor(0xC9, 0xA2, 0x27),
        new CoverColor(0x2B, 0xB6, 0x73),
        new CoverColor(0xE2, 0x3E, 0x8C),
        new CoverColor(0x8E, 0x6B, 0xE8));

    [StaFact]
    public void Get_WithRealCoverImage_ExtractsPaletteFromItsDominantColour()
    {
        var service = new CoverPaletteService();
        var bytes = Png(48, 48, (Red.R, Red.G, Red.B, 255));

        var palette = service.Get("track-red", bytes);

        Assert.NotNull(palette);
        var primary = palette!.Value.Primary;
        Assert.True(
            Math.Abs(primary.Red - Red.R) <= 6
            && Math.Abs(primary.Green - Red.G) <= 6
            && Math.Abs(primary.Blue - Red.B) <= 6,
            $"primary was {primary}");
        Assert.Equal(CoverPalette.ColorCount, palette.Value.Colors.Distinct().Count());
    }

    [StaFact]
    public void Get_InvalidBytesOrEmptyData_ReturnsNullSafely()
    {
        var service = new CoverPaletteService();

        Assert.Null(service.Get("invalid", [1, 2, 3]));
        Assert.Null(service.Get("empty", []));
        Assert.Null(service.Get("missing", null));
        Assert.Null(service.Get("no-key", null));
    }

    [Fact]
    public void Get_RepeatedSamplesOfTheSameTrack_ExtractOnce()
    {
        var calls = 0;
        var service = new CoverPaletteService(_ =>
        {
            calls++;
            return PaletteA;
        });
        var bytes = new byte[] { 1, 2, 3 };

        Assert.Equal(PaletteA, service.Get("track-a", bytes));
        Assert.Equal(PaletteA, service.Get("track-a", bytes));
        Assert.Equal(PaletteA, service.Get("track-a", bytes));
        Assert.Equal(1, calls);
    }

    [Fact]
    public void Get_FailedExtraction_IsCachedForThatTrack()
    {
        var calls = 0;
        var service = new CoverPaletteService(_ =>
        {
            calls++;
            return null;
        });
        var bytes = new byte[] { 9, 9, 9 };

        Assert.Null(service.Get("broken", bytes));
        Assert.Null(service.Get("broken", bytes));
        Assert.Equal(1, calls);
    }

    [Fact]
    public void Get_MissingBytes_NeitherExtractsNorShadowsALaterCover()
    {
        var calls = 0;
        var service = new CoverPaletteService(_ =>
        {
            calls++;
            return PaletteA;
        });

        Assert.Null(service.Get("track-x", null));
        Assert.Null(service.Get("track-x", []));
        Assert.Equal(0, calls);

        // A missing thumbnail is not a cached failure: a later real cover for
        // the same track still extracts.
        Assert.Equal(PaletteA, service.Get("track-x", [7]));
        Assert.Equal(1, calls);
    }

    [Fact]
    public void Get_WithoutTrackKey_ReturnsNull()
    {
        var calls = 0;
        var service = new CoverPaletteService(_ =>
        {
            calls++;
            return PaletteA;
        });

        Assert.Null(service.Get(string.Empty, [1, 2]));
        Assert.Equal(0, calls);
    }

    [Fact]
    public void Get_DistinctTracks_KeepDistinctPalettes()
    {
        var service = new CoverPaletteService(bytes => bytes[0] == 1 ? PaletteA : PaletteB);

        Assert.Equal(PaletteA, service.Get("a", [1]));
        Assert.Equal(PaletteB, service.Get("b", [2]));
        Assert.Equal(PaletteA, service.Get("a", [1]));
        Assert.Equal(PaletteB, service.Get("b", [2]));
    }

    [Fact]
    public void Get_CacheIsBounded_AndEvictsTheLeastRecentlyUsedTrack()
    {
        var calls = 0;
        var service = new CoverPaletteService(_ =>
        {
            calls++;
            return PaletteA;
        });
        var bytes = new byte[] { 1 };

        for (var index = 0; index < CoverPaletteService.CacheCapacity; index++)
        {
            service.Get($"track-{index}", bytes);
        }

        Assert.Equal(CoverPaletteService.CacheCapacity, calls);

        // Touch the oldest entry so the second oldest becomes the eviction victim.
        service.Get("track-0", bytes);
        Assert.Equal(CoverPaletteService.CacheCapacity, calls);

        service.Get("track-extra", bytes);
        Assert.Equal(CoverPaletteService.CacheCapacity + 1, calls);

        service.Get("track-0", bytes);
        Assert.Equal(CoverPaletteService.CacheCapacity + 1, calls);

        service.Get("track-1", bytes);
        Assert.Equal(CoverPaletteService.CacheCapacity + 2, calls);
    }

    [StaFact]
    public void Get_WorksWhenCalledFromABackgroundThread()
    {
        var bytes = Png(32, 32, (Red.R, Red.G, Red.B, 255));
        var service = new CoverPaletteService();

        var palette = Task.Run(() => service.Get("track-bg", bytes)).GetAwaiter().GetResult();

        Assert.NotNull(palette);
        var primary = palette!.Value.Primary;
        Assert.True(
            Math.Abs(primary.Red - Red.R) <= 6
            && Math.Abs(primary.Green - Red.G) <= 6
            && Math.Abs(primary.Blue - Red.B) <= 6,
            $"primary was {primary}");
    }

    private static byte[] Png(int width, int height, params (byte R, byte G, byte B, byte A)[] colors)
    {
        var bitmap = new WriteableBitmap(width, height, 96, 96, PixelFormats.Bgra32, null);
        var pixels = new byte[width * height * 4];
        var count = Math.Min(colors.Length, width * height);
        for (var index = 0; index < count; index++)
        {
            var (red, green, blue, alpha) = colors[index];
            var offset = index * 4;
            pixels[offset] = blue;
            pixels[offset + 1] = green;
            pixels[offset + 2] = red;
            pixels[offset + 3] = alpha;
        }

        bitmap.WritePixels(new Int32Rect(0, 0, width, height), pixels, width * 4, 0);

        var encoder = new PngBitmapEncoder();
        encoder.Frames.Add(BitmapFrame.Create(bitmap));
        using var stream = new MemoryStream();
        encoder.Save(stream);
        return stream.ToArray();
    }
}
