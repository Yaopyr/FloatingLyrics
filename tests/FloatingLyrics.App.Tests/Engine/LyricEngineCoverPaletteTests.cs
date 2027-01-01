using System.Diagnostics;
using System.IO;
using System.Windows.Threading;
using FloatingLyrics.App.Configuration;
using FloatingLyrics.App.Cover;
using FloatingLyrics.App.Engine;
using FloatingLyrics.App.Overlay;
using FloatingLyrics.App.Playback;
using FloatingLyrics.App.Tests.Settings;
using FloatingLyrics.Core.Config;
using FloatingLyrics.Core.Cover;
using FloatingLyrics.Core.Lyrics;
using FloatingLyrics.Core.Lyrics.Arbitration;
using FloatingLyrics.Core.Matching;

namespace FloatingLyrics.App.Tests.Engine;

/// <summary>
/// The engine's 封面调色板 flow, driven through the real engine with a fake
/// playback watcher and a stub lyrics provider. A track switch with a cover
/// keeps the previous palette exposed only until the new track's palette
/// resolves (no demo-palette flash in the settings swatches and stage), and the
/// first visible line of a track always waits for that palette, including when
/// a failed lyric load is retried.
/// </summary>
public class LyricEngineCoverPaletteTests
{
    // The engine's user-facing tray statuses; the test pins the exact wording
    // the retry path must not reach before the palette is ready.
    private const string LoadedStatus = "歌词已加载";
    private const string NoLyricStatus = "无歌词";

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
    public void TrackSwitchWithCover_KeepsThePreviousPaletteUntilTheNewOneResolves() => RunOnDispatcher(() =>
    {
        using var gate = new ManualResetEventSlim(false);
        var extractions = 0;
        using var fixture = new EngineFixture(bytes =>
        {
            if (Interlocked.Increment(ref extractions) == 1)
            {
                return PaletteA;
            }

            // The second track's extraction stays in flight until the test
            // releases it.
            gate.Wait(TimeSpan.FromSeconds(10));
            return PaletteB;
        });
        var engine = fixture.Engine;
        engine.Start();

        var changes = new List<CoverPalette?>();
        engine.CoverPaletteSource.Changed += () => changes.Add(engine.CoverPaletteSource.Current);

        // Track A resolves at once and is exposed to the settings stage.
        fixture.Watcher.Emit(Sample("Song A", [1, 2, 3]));
        Assert.True(PumpUntil(() => engine.CoverPaletteSource.Current == PaletteA), "Palette A never resolved.");
        Assert.Equal(new CoverPalette?[] { PaletteA }, changes);

        // Track B carries cover bytes whose extraction is still in flight: the
        // previous palette stays exposed, so the settings swatches and stage do
        // not flash the demo palette, and no change notification fires yet.
        fixture.Watcher.Emit(Sample("Song B", [4, 5, 6]));
        Pump(TimeSpan.FromMilliseconds(150));
        Assert.Equal(PaletteA, engine.CoverPaletteSource.Current);
        Assert.Equal(new CoverPalette?[] { PaletteA }, changes);

        // Once the new track's palette lands it is applied once, replacing the
        // held palette.
        gate.Set();
        try
        {
            Assert.True(PumpUntil(() => engine.CoverPaletteSource.Current == PaletteB), "Palette B never resolved.");
        }
        finally
        {
            gate.Set();
        }

        Assert.Equal(new CoverPalette?[] { PaletteA, PaletteB }, changes);
    });

    [StaFact]
    public void TrackWithoutCover_ClearsThePreviousPaletteAtOnce() => RunOnDispatcher(() =>
    {
        using var fixture = new EngineFixture(_ => PaletteA);
        var engine = fixture.Engine;
        engine.Start();

        fixture.Watcher.Emit(Sample("Song A", [1, 2, 3]));
        Assert.True(PumpUntil(() => engine.CoverPaletteSource.Current == PaletteA), "Palette A never resolved.");

        // No cover bytes: there is nothing to wait for, so the previous
        // track's palette is dropped immediately.
        fixture.Watcher.Emit(Sample("Song B", null));
        Assert.Null(engine.CoverPaletteSource.Current);
    });

    [StaFact]
    public void RetriedLyricLoad_StillWaitsForTheTrackPaletteBeforeShowingItsFirstLine() => RunOnDispatcher(() =>
    {
        using var gate = new ManualResetEventSlim(false);
        using var fixture = new EngineFixture(
            _ =>
            {
                gate.Wait(TimeSpan.FromSeconds(15));
                return PaletteA;
            },
            failFirstLyrics: 1);
        var engine = fixture.Engine;
        engine.Start();

        var loadedCount = 0;
        CoverPalette? paletteWhenLoaded = null;
        engine.StatusChanged += status =>
        {
            if (status == LoadedStatus)
            {
                loadedCount++;
                paletteWhenLoaded = engine.CoverPaletteSource.Current;
            }
        };

        // The cover extraction is held open while the first lyric load fails,
        // so the engine schedules a retry of the same track.
        fixture.Watcher.Emit(Sample("Song A", [1, 2, 3]));
        Assert.Equal(NoLyricStatus, engine.Status);
        Assert.Null(engine.CoverPaletteSource.Current);

        // Wait out the first retry delay, then deliver the playback sample that
        // triggers the retry.
        Pump(TimeSpan.FromMilliseconds(3200));
        fixture.Watcher.Emit(Sample("Song A", [1, 2, 3]));

        // The retried load must wait on the same track palette: its first line
        // is not shown while the palette is still unresolved.
        Pump(TimeSpan.FromMilliseconds(250));
        Assert.Equal(0, loadedCount);
        Assert.NotEqual(LoadedStatus, engine.Status);

        gate.Set();
        Assert.True(PumpUntil(() => loadedCount > 0), "The retried lyric load never completed.");
        Assert.Equal(PaletteA, paletteWhenLoaded);
        Assert.Equal(PaletteA, engine.CoverPaletteSource.Current);
    });

    /// <summary>
    /// Runs <paramref name="body"/> on the shared WPF test host with the
    /// dispatcher synchronisation context installed, so the engine's
    /// <c>ConfigureAwait(true)</c> continuations resume on the pumped
    /// dispatcher instead of the thread pool.
    /// </summary>
    private static void RunOnDispatcher(Action body) => WpfTestHost.Run(() =>
    {
        var previous = SynchronizationContext.Current;
        SynchronizationContext.SetSynchronizationContext(
            new DispatcherSynchronizationContext(Dispatcher.CurrentDispatcher));
        try
        {
            body();
        }
        finally
        {
            SynchronizationContext.SetSynchronizationContext(previous);
        }
    });

    private static PlaybackSample Sample(string title, byte[]? coverBytes) => new(
        title,
        "Artist",
        TimeSpan.FromMinutes(4),
        TimeSpan.Zero,
        IsPlaying: true,
        DateTimeOffset.Now,
        "fake",
        default,
        Fingerprint: $"{title}|Artist",
        CoverBytes: coverBytes);

    private static bool PumpUntil(Func<bool> condition, int timeoutMs = 5000)
    {
        var clock = Stopwatch.StartNew();
        while (!condition())
        {
            if (clock.ElapsedMilliseconds > timeoutMs)
            {
                return false;
            }

            Pump(TimeSpan.FromMilliseconds(10));
        }

        return true;
    }

    /// <summary>Keeps the dispatcher processing messages for <paramref name="duration"/>.</summary>
    private static void Pump(TimeSpan duration)
    {
        var frame = new DispatcherFrame();
        var timer = new DispatcherTimer(DispatcherPriority.Background, Dispatcher.CurrentDispatcher)
        {
            Interval = duration,
        };
        timer.Tick += (_, _) =>
        {
            timer.Stop();
            frame.Continue = false;
        };
        timer.Start();
        Dispatcher.PushFrame(frame);
    }

    private sealed class FakeWatcher : IPlaybackWatcher
    {
        public event Action<PlaybackSample?>? SampleReceived;

        public void Emit(PlaybackSample? sample) => SampleReceived?.Invoke(sample);

        public Task StartAsync(CancellationToken cancellationToken = default) => Task.CompletedTask;

        public ValueTask DisposeAsync() => ValueTask.CompletedTask;
    }

    /// <summary>
    /// One line-timed source whose search fails (no result) for the first
    /// <c>failFirst</c> calls, then returns a lyric whose first line only
    /// appears two minutes in, so seeking at position zero shows no line.
    /// </summary>
    private sealed class StubLyricsProvider : ILyricsProvider
    {
        private readonly int _failFirst;
        private int _calls;

        public StubLyricsProvider(int failFirst) => _failFirst = failFirst;

        public string Id => "stub";

        public string DisplayName => "Stub";

        public LyricsCapabilities Capabilities => LyricsCapabilities.LineTimed;

        public Task<IReadOnlyList<LyricsTrackCandidate>> SearchAsync(
            NowPlayingSong song,
            CancellationToken cancellationToken)
        {
            if (Interlocked.Increment(ref _calls) <= _failFirst)
            {
                return Task.FromResult<IReadOnlyList<LyricsTrackCandidate>>([]);
            }

            return Task.FromResult<IReadOnlyList<LyricsTrackCandidate>>(
                [new LyricsTrackCandidate("stub-1", song.Title, song.Artist, song.Duration)]);
        }

        public Task<LyricPayload?> FetchAsync(LyricsTrackCandidate track, CancellationToken cancellationToken) =>
            Task.FromResult<LyricPayload?>(new LyricPayload("[02:00.00]late first line\n", null, null));
    }

    private sealed class EngineFixture : IDisposable
    {
        private readonly string _root = Path.Combine(
            Path.GetTempPath(),
            "FloatingLyrics.EngineCoverPaletteTests",
            Guid.NewGuid().ToString("N"));
        private readonly MonitorService _monitors = new();
        private readonly ConfigService _config;
        private readonly OverlayManager _overlay;

        public EngineFixture(Func<byte[], CoverPalette?> extract, int failFirstLyrics = 0)
        {
            Directory.CreateDirectory(_root);
            _config = new ConfigService(new ConfigStore(Path.Combine(_root, "config.json")), Dispatcher.CurrentDispatcher);
            _overlay = new OverlayManager(_monitors, new GlyphBitmapCache(), _config);
            Watcher = new FakeWatcher();
            Engine = new LyricEngine(
                Watcher,
                new LyricsResolver([new StubLyricsProvider(failFirstLyrics)]),
                new LyricScheduler(),
                _overlay,
                _config,
                new CoverPaletteService(extract));
        }

        public FakeWatcher Watcher { get; }

        public LyricEngine Engine { get; }

        public void Dispose()
        {
            Engine.Dispose();
            _overlay.Dispose();
            _monitors.Dispose();
            _config.Dispose();
            try
            {
                Directory.Delete(_root, recursive: true);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                // A locked temp file must not fail the test.
            }
        }
    }
}
