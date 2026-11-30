using System.Diagnostics;
using System.Windows.Threading;

namespace FloatingLyrics.App.Overlay.Rendering;

/// <summary>
/// Shared 16 ms frame clock for every visible lyric surface. It runs only while
/// at least one surface is visible, reports the absolute time and the tick
/// delta, and keeps its stopwatch running across start/stop so pops keep their
/// wall-clock schedule (a line hidden during a pop resumes with the pop done).
/// </summary>
public sealed class OverlayFrameClock : IDisposable
{
    private const double FrameIntervalMs = 16;

    private readonly DispatcherTimer _timer;
    private readonly Stopwatch _stopwatch = new();
    private TimeSpan _last;
    private bool _disposed;

    public OverlayFrameClock()
    {
        _stopwatch.Start();
        _last = _stopwatch.Elapsed;
        _timer = new DispatcherTimer(DispatcherPriority.Render)
        {
            Interval = TimeSpan.FromMilliseconds(FrameIntervalMs),
        };
        _timer.Tick += OnTick;
    }

    /// <summary>Raised per frame with the absolute time and the tick delta in seconds.</summary>
    public event Action<TimeSpan, double>? Tick;

    public bool IsRunning => !_disposed && _timer.IsEnabled;

    /// <summary>Absolute time shared by every timeline; never reset on stop.</summary>
    public TimeSpan Now => _stopwatch.Elapsed;

    public void Start()
    {
        if (_disposed || _timer.IsEnabled)
        {
            return;
        }

        // A stopped clock must not hand a huge delta to the first resumed tick;
        // the absolute time still tells the timelines how much wall time passed.
        _last = _stopwatch.Elapsed;
        _timer.Start();
    }

    public void Stop()
    {
        _timer.Stop();
    }

    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        _timer.Stop();
        _timer.Tick -= OnTick;
        _stopwatch.Stop();
    }

    private void OnTick(object? sender, EventArgs e)
    {
        var now = _stopwatch.Elapsed;
        var delta = (now - _last).TotalSeconds;
        _last = now;
        if (double.IsNaN(delta) || delta < 0)
        {
            delta = 0;
        }

        Tick?.Invoke(now, delta);
    }
}
