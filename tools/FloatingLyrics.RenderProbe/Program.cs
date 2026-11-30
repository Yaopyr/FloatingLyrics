using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Threading;

namespace FloatingLyrics.RenderProbe;

/// <summary>
/// Throwaway spike for the 1.4 overlay renderer. Two real transparent layered
/// WPF windows, each 1200x300 DIP, each compositing 20 baked glyph quads at
/// 60 fps through the product's perspective matrix. Prints memory, CPU and
/// compose-time samples once per second and exits after the run window.
/// </summary>
internal static class Program
{
    private const double WindowWidthDip = 1200;
    private const double WindowHeightDip = 300;

    private static readonly TimeSpan TotalDuration = TimeSpan.FromSeconds(35);
    private static readonly TimeSpan Warmup = TimeSpan.FromSeconds(3);
    private static readonly TimeSpan ReportInterval = TimeSpan.FromSeconds(1);

    [STAThread]
    private static int Main()
    {
        // A GUI subsystem process has no console unless launched by one.
        AttachConsole(-1);

        var logPath = Path.Combine(
            Path.GetTempPath(),
            "fl-render-probe-" + DateTime.Now.ToString("yyyyMMdd-HHmmss", CultureInfo.InvariantCulture) + ".log");
        using var log = new StreamWriter(logPath, false) { AutoFlush = true };

        void Write(string line)
        {
            Console.WriteLine(line);
            log.WriteLine(line);
        }

        try
        {
            Run(Write, logPath);
            return 0;
        }
        catch (Exception exception)
        {
            Write("FAILED: " + exception);
            return 1;
        }
    }

    private static void Run(Action<string> write, string logPath)
    {
        var glyphs = ProbeCompositor.BakeLine(ProbeCompositor.DefaultLine);
        var app = new Application { ShutdownMode = ShutdownMode.OnExplicitShutdown };
        var surfaces = new[]
        {
            new ProbeSurface(glyphs, 120, 120),
            new ProbeSurface(glyphs, 120, 480),
        };

        foreach (var surface in surfaces)
        {
            surface.Show();
        }

        write($"FloatingLyrics.RenderProbe: {surfaces.Length} transparent windows "
            + $"{WindowWidthDip}x{WindowHeightDip} DIP, {glyphs.Count} glyphs at 2x, 60 fps");
        write($"log: {logPath}");

        var process = Process.GetCurrentProcess();
        var timer = new DispatcherTimer(DispatcherPriority.Render)
        {
            Interval = TimeSpan.FromMilliseconds(16),
        };
        var clock = Stopwatch.StartNew();
        var composeWatch = new Stopwatch();
        var frameTimes = new Queue<double>(64);
        var steadyPrivate = new List<double>();
        var steadyWorkingSet = new List<double>();
        var steadyCpu = new List<double>();
        var steadyCompose = new List<double>();

        var lastCpu = process.TotalProcessorTime;
        var lastReport = TimeSpan.Zero;

        timer.Tick += (_, _) =>
        {
            foreach (var surface in surfaces)
            {
                if (surface.Compositor is null)
                {
                    return;
                }
            }

            var time = clock.Elapsed.TotalSeconds;
            composeWatch.Restart();
            foreach (var surface in surfaces)
            {
                surface.Compositor!.Render(time);
            }

            composeWatch.Stop();
            frameTimes.Enqueue(composeWatch.Elapsed.TotalMilliseconds);
            if (frameTimes.Count > 60)
            {
                frameTimes.Dequeue();
            }

            var elapsed = clock.Elapsed;
            if (elapsed - lastReport < ReportInterval)
            {
                if (elapsed < TotalDuration)
                {
                    return;
                }
            }
            else
            {
                process.Refresh();
                var privateMb = process.PrivateMemorySize64 / 1048576.0;
                var workingSetMb = process.WorkingSet64 / 1048576.0;
                var cpu = process.TotalProcessorTime;
                var cpuDeltaMs = (cpu - lastCpu).TotalMilliseconds;
                lastCpu = cpu;
                var averageCompose = frameTimes.Count == 0 ? 0 : frameTimes.Average();
                var steady = elapsed >= Warmup;
                if (steady)
                {
                    steadyPrivate.Add(privateMb);
                    steadyWorkingSet.Add(workingSetMb);
                    steadyCpu.Add(cpuDeltaMs);
                    steadyCompose.Add(averageCompose);
                }

                write(string.Format(
                    CultureInfo.InvariantCulture,
                    "[{0,5:F1}s] {1,-6} private={2,7:F2}MB workingSet={3,7:F2}MB "
                    + "cpu={4,6:F1}ms/s composeAvg={5,6:F3}ms ({6} frames)",
                    elapsed.TotalSeconds,
                    steady ? "steady" : "warmup",
                    privateMb,
                    workingSetMb,
                    cpuDeltaMs,
                    averageCompose,
                    frameTimes.Count));
                lastReport = elapsed;
            }

            if (elapsed >= TotalDuration)
            {
                timer.Stop();
                WriteSummary(write, steadyPrivate, steadyWorkingSet, steadyCpu, steadyCompose);
                foreach (var surface in surfaces)
                {
                    surface.Close();
                }

                app.Shutdown();
            }
        };

        timer.Start();
        app.Run();
    }

    private static void WriteSummary(
        Action<string> write,
        List<double> privateMb,
        List<double> workingSetMb,
        List<double> cpuMs,
        List<double> composeMs)
    {
        write("=== SUMMARY (steady state, first 3s ignored) ===");
        if (privateMb.Count == 0)
        {
            write("no steady-state samples collected");
            return;
        }

        WriteStats(write, "private MB", privateMb);
        WriteStats(write, "workingSet MB", workingSetMb);
        WriteStats(write, "cpu ms/s", cpuMs);
        WriteStats(write, "compose ms (2 windows)", composeMs);
        write(string.Format(
            CultureInfo.InvariantCulture,
            "gate private<=85MB: {0}; gate compose<=3ms: {1}",
            privateMb.Max() <= 85.0 ? "PASS" : "FAIL",
            composeMs.Average() <= 3.0 ? "PASS" : "FAIL"));
    }

    private static void WriteStats(Action<string> write, string name, List<double> values)
    {
        if (values.Count == 0)
        {
            return;
        }

        write(string.Format(
            CultureInfo.InvariantCulture,
            "{0}: min={1:F2} avg={2:F2} max={3:F2} samples={4}",
            name,
            values.Min(),
            values.Average(),
            values.Max(),
            values.Count));
    }

    private sealed class ProbeSurface
    {
        private readonly Window _window;
        private readonly Image _image;
        private readonly IReadOnlyList<BakedGlyph> _glyphs;

        public ProbeSurface(IReadOnlyList<BakedGlyph> glyphs, double left, double top)
        {
            _glyphs = glyphs;
            _image = new Image
            {
                Stretch = Stretch.Fill,
                IsHitTestVisible = false,
            };
            _window = new Window
            {
                Width = WindowWidthDip,
                Height = WindowHeightDip,
                Left = left,
                Top = top,
                WindowStyle = WindowStyle.None,
                ResizeMode = ResizeMode.NoResize,
                AllowsTransparency = true,
                Background = Brushes.Transparent,
                Topmost = true,
                ShowInTaskbar = false,
                ShowActivated = false,
                WindowStartupLocation = WindowStartupLocation.Manual,
                Content = _image,

                // Nearly invisible, but still a real layered window render.
                Opacity = 0.01,
            };
            _window.Loaded += (_, _) => Initialize();
        }

        public ProbeCompositor? Compositor { get; private set; }

        public void Show() => _window.Show();

        public void Close() => _window.Close();

        private void Initialize()
        {
            var dpi = VisualTreeHelper.GetDpi(_image);
            Compositor = new ProbeCompositor(
                _glyphs,
                WindowWidthDip,
                WindowHeightDip,
                dpi.DpiScaleX,
                dpi.DpiScaleY);
            _image.Source = Compositor.Bitmap;
        }
    }

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern bool AttachConsole(int processId);
}
