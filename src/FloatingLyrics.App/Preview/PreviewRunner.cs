using System.IO;
using System.Windows.Threading;
using FloatingLyrics.App.Configuration;
using FloatingLyrics.App.Overlay;
using FloatingLyrics.App.Overlay.Rendering;
using FloatingLyrics.Core.Config;
using FloatingLyrics.Core.Cover;

namespace FloatingLyrics.App.Preview;

/// <summary>
/// Development-only runner that cycles sample lyric lines through the real
/// <see cref="OverlayManager"/> using random placement, then exits after 20 seconds.
/// </summary>
public sealed class PreviewRunner : IDisposable
{
    private const double LineIntervalMs = 1500;
    private const double LifetimeSeconds = 20;

    private static readonly (string Text, string? Translation)[] Samples =
    [
        ("夜空中最亮的星", "The brightest star in the night sky"),
        ("请指引我靠近你", "Please guide me closer to you"),
        ("透明歌词正在逐字弹出", "Transparent lyrics pop in one by one"),
        ("随机落点并完整显示在工作区内", "Random placement stays inside the work area"),
        ("我会一直陪着你直到天亮", "I will stay with you until dawn"),
    ];

    private readonly ConfigService _config;
    private readonly MonitorService _monitors;
    private readonly GlyphBitmapCache _cache;
    private readonly MaterialCapabilityService _materialCapabilities;
    private readonly OverlayManager _overlay;
    private readonly DispatcherTimer _lineTimer;
    private readonly DispatcherTimer _exitTimer;
    private int _next;
    private bool _disposed;

    public PreviewRunner()
    {
        // The preview uses an isolated default config so the user's real settings
        // are never read or written.
        var store = new ConfigStore(Path.Combine(
            Path.GetTempPath(),
            "FloatingLyrics",
            "preview-config.json"));
        _config = new ConfigService(store);

        // Deliberately exercise the translation subline; the product default is off.
        _config.Current.Lyrics.ShowTranslation = true;

        _monitors = new MonitorService();
        _cache = new GlyphBitmapCache();
        // Preview runs with real desktop capabilities, so a preview config with
        // an active material exercises the same real glass path as the overlay.
        _materialCapabilities = new MaterialCapabilityService();
        _overlay = new OverlayManager(_monitors, _cache, _config, materialCapabilities: _materialCapabilities);

        // Preview mode has no real track or cover: while 封面取色 is on, the
        // lines and preview use the built-in 演示封面调色板.
        _overlay.SetCoverPalette(DemoCoverPalette.Default);

        _lineTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(LineIntervalMs) };
        _lineTimer.Tick += OnLineTick;

        _exitTimer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(LifetimeSeconds) };
        _exitTimer.Tick += OnExitTick;
    }

    public void Start()
    {
        ShowNext();
        _lineTimer.Start();
        _exitTimer.Start();
    }

    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        _lineTimer.Stop();
        _exitTimer.Stop();
        _lineTimer.Tick -= OnLineTick;
        _exitTimer.Tick -= OnExitTick;
        _overlay.Dispose();
        _materialCapabilities.Dispose();
        _monitors.Dispose();
        _config.Dispose();
    }

    private void ShowNext()
    {
        var sample = Samples[_next % Samples.Length];
        _next++;
        _overlay.ShowPreview(sample.Text, sample.Translation);
    }

    private void OnLineTick(object? sender, EventArgs e) => ShowNext();

    private void OnExitTick(object? sender, EventArgs e)
    {
        _exitTimer.Stop();
        System.Windows.Application.Current?.Shutdown();
    }
}
