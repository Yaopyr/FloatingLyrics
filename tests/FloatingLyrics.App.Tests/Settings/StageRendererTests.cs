using System.Diagnostics;
using System.Reflection;
using FloatingLyrics.App.Overlay;
using FloatingLyrics.App.Settings.Stage;
using FloatingLyrics.Core.Config;
using Xunit.Abstractions;

namespace FloatingLyrics.App.Tests.Settings;

/// <summary>
/// Covers the in-window stage renderer: it must produce a visible frame from the
/// real compositor, keep every pixel premultiplied, skip idle frames without
/// touching the buffer, rebuild on configuration changes, and own a separate
/// 4 MB glyph cache instead of borrowing the overlay's.
/// </summary>
public class StageRendererTests
{
    private const int Width = 640;
    private const int Height = 360;
    private const int Stride = Width * 4;

    private readonly ITestOutputHelper _output;

    public StageRendererTests(ITestOutputHelper output) => _output = output;

    /// <summary>
    /// Every test passes a no-op log hook so the stage never writes into the
    /// user's real <c>%APPDATA%\FloatingLyrics\logs</c> directory.
    /// </summary>
    private static StageRenderer CreateRenderer(int width = Width, int height = Height) =>
        new(width, height, _ => { });

    [StaFact]
    public void FirstFrame_IsRenderedAndContainsVisiblePixels()
    {
        using var renderer = CreateRenderer();
        renderer.Rebuild(AppConfig.CreateDefault());
        var buffer = new byte[Stride * Height];

        // The stage anchors StartedAt to the first frame; at that instant every
        // unit is fill 0 and the unsung glyphs are fully transparent (ADR-0010).
        // Bootstrap once at Zero, then sample a short tick later so the popped
        // unit leaves its sung side in the measured frame.
        renderer.RenderFrame(TimeSpan.Zero, 0, buffer, Stride);
        var rendered = renderer.RenderFrame(TimeSpan.FromMilliseconds(60), 0, buffer, Stride);

        Assert.True(rendered);
        Assert.Contains(EnumerateAlphas(buffer), alpha => alpha > 0);
    }

    [StaFact]
    public void FirstUnitGap_IsOneInterval()
    {
        var config = AppConfig.CreateDefault();
        config.Layout.MaxVisibleLines = 1;

        using var renderer = CreateRenderer();
        renderer.Rebuild(config);
        var buffer = new byte[Stride * Height];

        Assert.True(renderer.RenderFrame(TimeSpan.Zero, 0, buffer, Stride));

        // Unit 0 starts at -120 ms, so unit 1 must be due at 0 ms: after the
        // first frame two units are already popped. A 240 ms first gap would
        // leave only unit 0 popped here.
        Assert.Equal(2, renderer.FirstLinePoppedUnits);
    }

    /// <summary>
    /// Design doc section 8.4 worst case: five lines composited and scaled in one
    /// frame. The test only proves the frame is produced; the measured cost is
    /// written to the test output instead of asserted on (wall-clock assertions
    /// are flaky on a shared runner).
    /// </summary>
    [StaFact]
    public void FiveLines_RenderACompleteFrame()
    {
        var config = AppConfig.CreateDefault();
        config.Layout.MaxVisibleLines = 5;

        using var renderer = CreateRenderer();
        renderer.Rebuild(config);
        var buffer = new byte[Stride * Height];

        // Bootstrap the lines (StartedAt anchors to the first frame), then the
        // measured first frame ticks forward so the popped units have sung ink.
        renderer.RenderFrame(TimeSpan.Zero, 0, buffer, Stride);

        var watch = Stopwatch.StartNew();
        var rendered = renderer.RenderFrame(TimeSpan.FromMilliseconds(60), 0, buffer, Stride);
        watch.Stop();
        var firstFrameMs = watch.Elapsed.TotalMilliseconds;

        Assert.True(rendered);
        Assert.Contains(EnumerateAlphas(buffer), alpha => alpha > 0);

        // The first frame also bakes every glyph and may exceed the budget, so
        // the guard degrades the next frame. The third frame is a warm full
        // five-line composite and is the representative steady-state cost.
        var degraded = new byte[Stride * Height];
        Assert.True(renderer.RenderFrame(TimeSpan.FromMilliseconds(80), 0.016, degraded, Stride));

        var warm = new byte[Stride * Height];
        watch.Restart();
        var renderedWarm = renderer.RenderFrame(TimeSpan.FromMilliseconds(96), 0.016, warm, Stride);
        watch.Stop();

        Assert.True(renderedWarm);
        Assert.Contains(EnumerateAlphas(warm), alpha => alpha > 0);
        _output.WriteLine(
            $"Five-line stage frame at {Width}x{Height}: first {firstFrameMs:F2} ms, warm full {watch.Elapsed.TotalMilliseconds:F2} ms");
    }

    /// <summary>
    /// A style change (font size) must keep the current sample, the already
    /// popped units and the line start time so the animation does not restart.
    /// </summary>
    [StaFact]
    public void RebuildPreservingPlayback_KeepsTheSampleAndPoppedUnits()
    {
        var config = AppConfig.CreateDefault();
        config.Layout.MaxVisibleLines = 1;
        config.Animation.FloatAmplitude = 0;
        config.Animation.ShakeAmplitude = 0;

        using var renderer = CreateRenderer();
        renderer.Rebuild(config);
        var buffer = new byte[Stride * Height];

        Assert.True(renderer.RenderFrame(TimeSpan.Zero, 0, buffer, Stride));
        Assert.True(renderer.RenderFrame(TimeSpan.FromMilliseconds(400), 0, buffer, Stride));

        var popped = renderer.FirstLinePoppedUnits;
        var sample = renderer.FirstLineSampleIndex;
        Assert.True(popped > 2, "The test needs more than the first two units popped.");

        config.Appearance.FontSize = 32;
        renderer.Rebuild(config, preservePlayback: true);

        Assert.Equal(popped, renderer.FirstLinePoppedUnits);
        Assert.Equal(sample, renderer.FirstLineSampleIndex);

        var after = new byte[Stride * Height];
        // The preserve rebuild resets the per-slot start anchor, so bootstrap a
        // fresh frame first, then tick forward for the measured composite.
        renderer.RenderFrame(TimeSpan.FromMilliseconds(420), 0, after, Stride);
        Assert.True(renderer.RenderFrame(TimeSpan.FromMilliseconds(480), 0, after, Stride));
        Assert.Contains(EnumerateAlphas(after), alpha => alpha > 0);
    }

    /// <summary>
    /// Changing the visible-line count changes the slot structure, so the
    /// documented rule falls back to a full restart from the first sample.
    /// </summary>
    [StaFact]
    public void RebuildPreservingPlayback_RestartsWhenTheSlotCountChanges()
    {
        var config = AppConfig.CreateDefault();
        config.Layout.MaxVisibleLines = 1;
        config.Animation.FloatAmplitude = 0;
        config.Animation.ShakeAmplitude = 0;

        using var renderer = CreateRenderer();
        renderer.Rebuild(config);
        var buffer = new byte[Stride * Height];

        Assert.True(renderer.RenderFrame(TimeSpan.Zero, 0, buffer, Stride));
        Assert.True(renderer.RenderFrame(TimeSpan.FromMilliseconds(400), 0, buffer, Stride));
        Assert.True(renderer.FirstLinePoppedUnits > 0);

        config.Layout.MaxVisibleLines = 2;
        renderer.Rebuild(config, preservePlayback: true);

        Assert.Equal(0, renderer.FirstLinePoppedUnits);
        Assert.Equal(0, renderer.FirstLineSampleIndex);
    }

    [StaFact]
    public void EveryPixel_StaysPremultiplied()
    {
        using var renderer = CreateRenderer();
        renderer.Rebuild(AppConfig.CreateDefault());
        var buffer = new byte[Stride * Height];

        Assert.True(renderer.RenderFrame(TimeSpan.Zero, 0, buffer, Stride));

        var violations = 0;
        var firstViolation = -1;
        for (var index = 0; index < buffer.Length; index += 4)
        {
            var alpha = buffer[index + 3];
            if (buffer[index] <= alpha && buffer[index + 1] <= alpha && buffer[index + 2] <= alpha)
            {
                continue;
            }

            violations++;
            if (firstViolation < 0)
            {
                firstViolation = index / 4;
            }
        }

        Assert.True(
            violations == 0,
            $"Expected every pixel to satisfy B/G/R <= A, found {violations} violation(s), first at pixel {firstViolation}.");
    }

    [StaFact]
    public void RepeatedFrame_WithSameTimeAndNoAnimation_WritesNothing()
    {
        // Float and shake keep the timeline active forever, so disable both to
        // reach the idle hold phase the frame budget relies on. One visible line
        // keeps the degraded (budget-guard) frame from leaving a skipped second
        // slot with an unsaved frame version that would trigger an extra repaint.
        var config = AppConfig.CreateDefault();
        config.Layout.MaxVisibleLines = 1;
        config.Animation.FloatAmplitude = 0;
        config.Animation.ShakeAmplitude = 0;

        using var renderer = CreateRenderer();
        renderer.Rebuild(config);
        var buffer = new byte[Stride * Height];

        Assert.True(renderer.RenderFrame(TimeSpan.Zero, 0, buffer, Stride));

        // Jump past the synthetic line End (5 s) so every unit has finished
        // wiping and the line rests in its hold phase (before HoldUntil ≈ 6.24 s).
        Assert.True(renderer.RenderFrame(TimeSpan.FromSeconds(5.5), 0, buffer, Stride));
        var snapshot = (byte[])buffer.Clone();

        Assert.False(renderer.RenderFrame(TimeSpan.FromSeconds(5.5), 0, buffer, Stride));
        Assert.Equal(snapshot, buffer);
    }

    [StaFact]
    public void LargerFont_ChangesTheVisiblePixelCount()
    {
        using var renderer = CreateRenderer();

        var small = AppConfig.CreateDefault();
        small.Appearance.FontSize = 24;
        renderer.Rebuild(small);
        var smallBuffer = new byte[Stride * Height];
        renderer.RenderFrame(TimeSpan.Zero, 0, smallBuffer, Stride);
        Assert.True(renderer.RenderFrame(TimeSpan.FromMilliseconds(60), 0, smallBuffer, Stride));
        var smallCount = CountVisible(smallBuffer);

        var large = AppConfig.CreateDefault();
        large.Appearance.FontSize = 72;
        renderer.Rebuild(large);
        var largeBuffer = new byte[Stride * Height];
        renderer.RenderFrame(TimeSpan.Zero, 0, largeBuffer, Stride);
        Assert.True(renderer.RenderFrame(TimeSpan.FromMilliseconds(60), 0, largeBuffer, Stride));
        var largeCount = CountVisible(largeBuffer);

        Assert.True(smallCount > 0, "The small-font frame must contain visible pixels.");
        Assert.NotEqual(smallCount, largeCount);
    }

    [StaFact]
    public void Dispose_ThenRender_ThrowsAndSecondDisposeIsSafe()
    {
        var renderer = CreateRenderer();
        renderer.Rebuild(AppConfig.CreateDefault());
        Assert.True(renderer.StageBufferBytes > 0, "The stage buffer must exist before Dispose.");

        renderer.Dispose();

        // The ~3.6 MB virtual screen is released immediately, not left to the GC.
        Assert.Equal(0, renderer.StageBufferBytes);

        var buffer = new byte[Stride * Height];
        Assert.Throws<ObjectDisposedException>(() =>
            renderer.RenderFrame(TimeSpan.Zero, 0, buffer, Stride));

        renderer.Dispose();
    }

    [StaFact]
    public void UsesItsOwnFourMegabyteGlyphCacheAndNoOverlayManager()
    {
        using var renderer = CreateRenderer();

        Assert.Equal(4L * 1024 * 1024, renderer.GlyphCacheBudgetBytes);
        AssertDoesNotReferenceOverlayManager(typeof(StageRenderer));
    }

    [StaFact]
    public void ScaleBilinear_PreservesTopDownRowOrder()
    {
        // 2x2 premultiplied BGRA: top row red, bottom row blue.
        var source = new byte[2 * 2 * 4];
        WritePixel(source, 2, 0, 0, blue: 0, green: 0, red: 255);
        WritePixel(source, 2, 1, 0, blue: 0, green: 0, red: 255);
        WritePixel(source, 2, 0, 1, blue: 255, green: 0, red: 0);
        WritePixel(source, 2, 1, 1, blue: 255, green: 0, red: 0);

        var target = new byte[2 * 2 * 4];

        StageRenderer.ScaleBilinear(source, 2, 2, target, 2, 2, 2 * 4);

        Assert.Equal(255, target[(0 * 2 + 0) * 4 + 2]);
        Assert.Equal(255, target[(1 * 2 + 0) * 4 + 0]);
        Assert.Equal(0, target[(1 * 2 + 0) * 4 + 2]);
    }

    private static IEnumerable<byte> EnumerateAlphas(byte[] buffer)
    {
        for (var index = 3; index < buffer.Length; index += 4)
        {
            yield return buffer[index];
        }
    }

    private static int CountVisible(byte[] buffer)
    {
        var count = 0;
        for (var index = 3; index < buffer.Length; index += 4)
        {
            if (buffer[index] > 0)
            {
                count++;
            }
        }

        return count;
    }

    private static void WritePixel(
        byte[] buffer,
        int width,
        int x,
        int y,
        byte blue,
        byte green,
        byte red)
    {
        var index = (y * width + x) * 4;
        buffer[index] = blue;
        buffer[index + 1] = green;
        buffer[index + 2] = red;
        buffer[index + 3] = 255;
    }

    private static void AssertDoesNotReferenceOverlayManager(Type type)
    {
        const BindingFlags flags =
            BindingFlags.Instance | BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic;
        var overlayManager = typeof(OverlayManager);

        foreach (var field in type.GetFields(flags))
        {
            Assert.NotEqual(overlayManager, field.FieldType);
        }

        foreach (var property in type.GetProperties(flags))
        {
            Assert.NotEqual(overlayManager, property.PropertyType);
        }

        foreach (var constructor in type.GetConstructors(flags))
        {
            Assert.DoesNotContain(constructor.GetParameters(), parameter => parameter.ParameterType == overlayManager);
        }

        foreach (var method in type.GetMethods(flags))
        {
            Assert.NotEqual(overlayManager, method.ReturnType);
            Assert.DoesNotContain(method.GetParameters(), parameter => parameter.ParameterType == overlayManager);
        }
    }
}
