using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Threading;

namespace FloatingLyrics.RenderProbe;

/// <summary>
/// Throwaway spike for the 1.4 overlay renderer. Two real 1200x300 DIP surfaces
/// composite 20 baked glyph quads at 60 fps through the product's perspective
/// matrix. `wpf` mode hosts them in transparent layered WPF windows;
/// `win32` mode hosts them in WS_EX_LAYERED Win32 windows presented with
/// UpdateLayeredWindow from a DIB section. Prints memory, CPU and compose-time
/// samples once per second, saves one PNG and exits after the run window.
/// </summary>
internal static class Program
{
    private const double WindowWidthDip = 1200;
    private const double WindowHeightDip = 300;

    private static readonly TimeSpan TotalDuration = TimeSpan.FromSeconds(35);
    private static readonly TimeSpan Warmup = TimeSpan.FromSeconds(3);
    private static readonly TimeSpan ReportInterval = TimeSpan.FromSeconds(1);

    [STAThread]
    private static int Main(string[] args)
    {
        // A GUI subsystem process has no console unless launched by one.
        AttachConsole(-1);

        var mode = ResolveMode(args);
        if (mode == "win32")
        {
            // WPF may never create an HwndSource in this mode, so make the
            // process DPI aware ourselves before creating any Win32 window.
            SetProcessDpiAwarenessContext(new IntPtr(-4));
        }

        var logPath = Path.Combine(
            Path.GetTempPath(),
            $"fl-render-probe-{mode}-{DateTime.Now:yyyyMMdd-HHmmss}.log");
        using var log = new StreamWriter(logPath, false) { AutoFlush = true };

        void Write(string line)
        {
            Console.WriteLine(line);
            log.WriteLine(line);
        }

        try
        {
            Run(mode, Write, logPath);
            return 0;
        }
        catch (Exception exception)
        {
            Write("FAILED: " + exception);
            return 1;
        }
    }

    private static void Run(string mode, Action<string> write, string logPath)
    {
        var glyphs = ProbeCompositor.BakeLine(ProbeCompositor.DefaultLine);
        var app = new Application { ShutdownMode = ShutdownMode.OnExplicitShutdown };

        IProbeSurface[] surfaces = mode == "win32"
            ?
            [
                new Win32ProbeSurface(glyphs, 120, 120),
                new Win32ProbeSurface(glyphs, 120, 480),
            ]
            :
            [
                new WpfProbeSurface(glyphs, 120, 120),
                new WpfProbeSurface(glyphs, 120, 480),
            ];

        foreach (var surface in surfaces)
        {
            surface.Start();
        }

        var pngPath = Path.Combine(FindRepoRoot(), "artifacts", "probe", mode + "-composed.png");
        write($"FloatingLyrics.RenderProbe [{mode}]: {surfaces.Length} surfaces "
            + $"{WindowWidthDip}x{WindowHeightDip} DIP, {glyphs.Count} glyphs at 2x, 60 fps");
        write($"log: {logPath}");
        write($"png: {pngPath}");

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
        var readyLogged = false;

        timer.Tick += (_, _) =>
        {
            foreach (var surface in surfaces)
            {
                if (!surface.IsReady)
                {
                    return;
                }
            }

            if (!readyLogged)
            {
                write(surfaces[0].Description);
                readyLogged = true;
            }

            var time = clock.Elapsed.TotalSeconds;
            composeWatch.Restart();
            foreach (var surface in surfaces)
            {
                surface.Render(time);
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
                surfaces[0].SavePng(pngPath);
                write("png saved");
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

    private static string ResolveMode(string[] args)
    {
        for (var i = 0; i < args.Length; i++)
        {
            var argument = args[i];
            if (argument.Equals("--mode", StringComparison.OrdinalIgnoreCase)
                && i + 1 < args.Length)
            {
                return NormalizeMode(args[i + 1]);
            }

            if (argument.StartsWith("--mode=", StringComparison.OrdinalIgnoreCase))
            {
                return NormalizeMode(argument["--mode=".Length..]);
            }

            if (argument.Equals("wpf", StringComparison.OrdinalIgnoreCase)
                || argument.Equals("win32", StringComparison.OrdinalIgnoreCase))
            {
                return NormalizeMode(argument);
            }
        }

        return "wpf";
    }

    private static string NormalizeMode(string value) =>
        value.Equals("win32", StringComparison.OrdinalIgnoreCase) ? "win32" : "wpf";

    private static string FindRepoRoot()
    {
        var directory = new DirectoryInfo(AppContext.BaseDirectory);
        while (directory is not null)
        {
            if (File.Exists(Path.Combine(directory.FullName, "FloatingLyrics.sln")))
            {
                return directory.FullName;
            }

            directory = directory.Parent;
        }

        return Directory.GetCurrentDirectory();
    }

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern bool AttachConsole(int processId);

    [DllImport("user32.dll", SetLastError = true)]
    private static extern bool SetProcessDpiAwarenessContext(IntPtr value);
}
