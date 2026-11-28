using System.Runtime.InteropServices;
using System.Windows.Media;
using System.Windows.Threading;
using FloatingLyrics.App.Overlay;
using FloatingLyrics.Core.Config;
using FloatingLyrics.Core.Lyrics;
using FloatingLyrics.Core.Placement;

namespace FloatingLyrics.App.Preview;

/// <summary>
/// Development-only runner that shows three sample lyric lines with the default
/// appearance/animation settings, then exits after 20 seconds.
/// </summary>
public sealed class PreviewRunner
{
    private static readonly (double X, double Y)[] LinePositions = [(120, 120), (520, 360), (260, 640)];
    private const double WindowPadding = 64;
    private const double UnitIntervalMs = 90;
    private const double LineIntervalMs = 1200;

    private readonly AppConfig _config = AppConfig.CreateDefault();
    private readonly GlyphBitmapCache _cache = new();
    private readonly Random _random = new(20261128);
    private readonly List<LyricLineWindow> _windows = [];
    private readonly List<DispatcherTimer> _unitTimers = [];
    private readonly LyricLine[] _lines;
    private readonly double _dpiScale;
    private int _nextLine;

    public PreviewRunner()
    {
        // The preview deliberately exercises the translation subline; the product
        // default (ShowTranslation = false) is unchanged.
        _config.Lyrics.ShowTranslation = true;
        _lines = CreateSampleLines();
        _dpiScale = GetSystemDpiScale();
    }

    public void Start()
    {
        ShowNextLine();

        var lineTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(LineIntervalMs) };
        lineTimer.Tick += (_, _) =>
        {
            if (_nextLine < _lines.Length)
            {
                ShowNextLine();
            }
            else
            {
                lineTimer.Stop();
            }
        };
        lineTimer.Start();

        var exitTimer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(20) };
        exitTimer.Tick += (_, _) =>
        {
            exitTimer.Stop();
            System.Windows.Application.Current?.Shutdown();
        };
        exitTimer.Start();
    }

    private void ShowNextLine()
    {
        var index = _nextLine++;
        if (index >= _lines.Length)
        {
            return;
        }

        var line = _lines[index];
        var style = new LineStyleFactory().Create(_config, index, _dpiScale, _random);
        var animation = new AnimationSettings(
            _config.Animation.Elastic,
            _config.Animation.Rotate,
            _config.Animation.FlyIn,
            _config.Animation.SpeedMultiplier,
            _config.Animation.JitterPixels,
            _config.Animation.JitterDegrees);
        var translation = _config.Lyrics.ShowTranslation
            ? new TranslationStyle(0.55, 0.85)
            : null;

        var visual = new LyricLineVisual(line, style, _cache, animation, translation);
        var window = new LyricLineWindow(visual, WindowPadding);
        _windows.Add(window);
        window.Show();

        var (dipX, dipY) = LinePositions[index % LinePositions.Length];
        var screen = System.Windows.Forms.Screen.PrimaryScreen;
        var originX = screen?.Bounds.Left ?? 0;
        var originY = screen?.Bounds.Top ?? 0;
        var dpiScale = VisualTreeHelper.GetDpi(window).PixelsPerDip;
        if (dpiScale <= 0)
        {
            dpiScale = _dpiScale;
        }

        window.PlaceAt(new PixelRect(
            originX + dipX * dpiScale,
            originY + dipY * dpiScale,
            (visual.ContentSize.Width + WindowPadding * 2) * dpiScale,
            (visual.ContentSize.Height + WindowPadding * 2) * dpiScale));

        var unitIndex = 0;
        var unitTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(UnitIntervalMs) };
        unitTimer.Tick += (_, _) =>
        {
            if (unitIndex < line.Units.Count)
            {
                visual.Pop(unitIndex++, animate: true);
                return;
            }

            unitTimer.Stop();
            _unitTimers.Remove(unitTimer);
            visual.ShowTranslation();
        };
        _unitTimers.Add(unitTimer);
        unitTimer.Start();
    }

    private static double GetSystemDpiScale()
    {
        var dpi = NativeMethods.GetDpiForSystem();
        return dpi > 0 ? dpi / 96.0 : 1.0;
    }

    private static LyricLine[] CreateSampleLines() =>
    [
        CreateLine(
            "夜空中最亮的星",
            "The brightest star in the night sky",
            [.. "夜空中最亮的星".Select(c => (c.ToString(), false))]),
        CreateLine(
            "请指引我靠近你",
            "Please guide me closer to you",
            [("请指引", false), ("我靠近", true), ("你", true)]),
        CreateLine(
            "透明歌词正在逐字弹出",
            "Transparent lyrics pop in one by one",
            [("透明歌词", false), ("逐字", true), ("弹出", true)]),
    ];

    private static LyricLine CreateLine(
        string text,
        string translation,
        IReadOnlyList<(string Text, bool SpaceBefore)> units)
    {
        var unitList = units
            .Select((unit, index) => new LyricUnit(
                unit.Text,
                TimeSpan.FromMilliseconds(index * 120),
                unit.SpaceBefore))
            .ToArray();
        return new LyricLine(TimeSpan.Zero, TimeSpan.FromSeconds(8), text, translation, unitList);
    }

    private static class NativeMethods
    {
        [DllImport("user32.dll")]
        internal static extern uint GetDpiForSystem();
    }
}
