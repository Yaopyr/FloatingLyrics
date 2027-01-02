using System.IO;
using System.Runtime.InteropServices;
using System.Windows;
using FloatingLyrics.App.Infrastructure;
using FloatingLyrics.Core.Config;
using FloatingLyrics.Core.Materials;
using Microsoft.Win32;

namespace FloatingLyrics.App.Overlay.Rendering;

/// <summary>
/// The cheap environment inputs for real glass detection (ADR-0014). Pure data
/// so the capability decision can be tested without a Windows desktop.
/// </summary>
/// <param name="Windows11">The OS is Windows 11 (build 22000+), required for the host-backdrop composition path.</param>
/// <param name="TransparencyEffectsEnabled">The user's Windows "Transparency effects" setting is on.</param>
/// <param name="HighContrastEnabled">High contrast mode is on; system materials are suppressed.</param>
/// <param name="PowerSaverEnabled">Battery saver is on; Windows disables acrylic while it is.</param>
/// <param name="SelfExtractReady">The single-file self-extract directory (%TEMP%\.net) is writable.</param>
public readonly record struct MaterialEnvironment(
    bool Windows11,
    bool TransparencyEffectsEnabled,
    bool HighContrastEnabled,
    bool PowerSaverEnabled,
    bool SelfExtractReady);

/// <summary>
/// Outcome of the expensive runtime probe: activating Win2D, creating the
/// shared <c>CanvasDevice</c> and creating the shared compositor plus graphics
/// device. Each flag mirrors one <see cref="GlyphMaterialCapabilities"/> gate.
/// </summary>
public readonly record struct MaterialRuntimeProbe(
    bool Win2DActivationReady,
    bool CanvasDeviceReady,
    bool GlassCompositorAvailable);

/// <summary>
/// App-side detector for real host-backdrop glass (ADR-0014), the single
/// source of truth for <see cref="GlyphMaterialCapabilities"/> in the running
/// app. Cheap checks (Windows build, transparency effects, high contrast,
/// power saver, %TEMP% writability) run at construction and on
/// <see cref="Refresh"/>; the expensive runtime probe (Win2D activation plus
/// shared <c>CanvasDevice</c>/<c>Compositor</c>/<c>CompositionGraphicsDevice</c>
/// creation) only runs lazily when an active material is first prepared, so
/// Standard-only users pay nothing. A runtime or per-line failure is reported
/// once, degrades the capabilities to "glass unavailable" (resolving to the
/// clean <see cref="GlyphRenderMode.MaterialFallback"/>) and raises
/// <see cref="Changed"/>; the degraded state resets when the material is
/// turned off (or the app restarts), so glass can recover.
/// </summary>
public sealed class MaterialCapabilityService : IDisposable
{
    private readonly Func<MaterialEnvironment> _environmentProvider;
    private readonly Func<MaterialRuntimeProbe> _runtimeProbe;
    private readonly Action<string, Exception?> _logFailure;

    private MaterialEnvironment _environment;
    private MaterialRuntimeProbe? _runtime;
    private bool _runtimeDegraded;
    private bool _disposed;
    private GlyphMaterialCapabilities _current;

    /// <summary>Creates the service with the real Windows detectors.</summary>
    public MaterialCapabilityService()
        : this(DetectEnvironment, ProbeRuntime, DefaultLog)
    {
    }

    /// <summary>Test seam: injects the environment and runtime probe sources.</summary>
    internal MaterialCapabilityService(
        Func<MaterialEnvironment> environmentProvider,
        Func<MaterialRuntimeProbe> runtimeProbe,
        Action<string, Exception?>? logFailure = null)
    {
        _environmentProvider = environmentProvider ?? throw new ArgumentNullException(nameof(environmentProvider));
        _runtimeProbe = runtimeProbe ?? throw new ArgumentNullException(nameof(runtimeProbe));
        _logFailure = logFailure ?? DefaultLog;
        _environment = SafeDetectEnvironment();
        _current = Evaluate(_environment, null);
    }

    /// <summary>Raised (on the UI thread) whenever <see cref="Current"/> changes.</summary>
    public event EventHandler? Changed;

    /// <summary>The last resolved capability set.</summary>
    public GlyphMaterialCapabilities Current => _current;

    /// <summary>True after a runtime or per-line glass failure until the material is reset.</summary>
    public bool IsRuntimeDegraded => _runtimeDegraded;

    /// <summary>
    /// Whether the appearance resolves to an active material (anything other
    /// than Standard with non-zero strength). This is the trigger for the
    /// lazy runtime probe.
    /// </summary>
    public static bool IsMaterialActive(AppearanceConfig appearance)
    {
        ArgumentNullException.ThrowIfNull(appearance);
        return appearance.Material != GlyphMaterial.Standard
            && appearance.Material != 0
            && GlyphMaterialPolicy.NormalizeStrength(appearance.MaterialStrength) > 0;
    }

    /// <summary>
    /// Evaluates the capability gates from a cheap environment snapshot and an
    /// optional runtime probe result. Pure and deterministic; the runtime flags
    /// stay false while no probe has succeeded, so the result is the safe
    /// "glass unavailable" set that resolves to the material fallback.
    /// </summary>
    public static GlyphMaterialCapabilities Evaluate(MaterialEnvironment environment, MaterialRuntimeProbe? runtime)
    {
        var win2d = runtime?.Win2DActivationReady ?? false;
        var canvasDevice = runtime?.CanvasDeviceReady ?? false;
        var compositor = runtime?.GlassCompositorAvailable ?? false;
        return new GlyphMaterialCapabilities
        {
            GlassCompositorAvailable = environment.Windows11 && compositor,
            TransparencyEffectsEnabled = environment.TransparencyEffectsEnabled,
            PowerSaverEnabled = environment.PowerSaverEnabled,
            HighContrastEnabled = environment.HighContrastEnabled,
            Win2DActivationReady = win2d,
            SelfExtractReady = environment.SelfExtractReady,
            CanvasDeviceReady = canvasDevice,
        };
    }

    /// <summary>
    /// Returns the capability set for preparing a line. When
    /// <paramref name="materialActive"/> is true the runtime probe runs once
    /// (lazily); a failed probe degrades the service instead of throwing. The
    /// result is safe to pass straight to <see cref="LinePreparation.Plan"/>.
    /// </summary>
    public GlyphMaterialCapabilities GetCapabilities(bool materialActive)
    {
        if (_disposed)
        {
            return GlyphMaterialCapabilities.Unavailable;
        }

        if (materialActive && _runtime is null && !_runtimeDegraded)
        {
            RunRuntimeProbe();
        }

        UpdateCurrent();
        return _current;
    }

    /// <summary>
    /// Re-runs the cheap environment checks (for example after the user
    /// toggled transparency effects). When the material is no longer active, a
    /// previous runtime degradation is cleared so the next activation probes
    /// again; while the material stays active the failure is not retried in a
    /// loop, so the single log line is not repeated.
    /// </summary>
    public void Refresh(bool materialActive)
    {
        if (_disposed)
        {
            return;
        }

        _environment = SafeDetectEnvironment();
        if (!materialActive && _runtimeDegraded)
        {
            _runtimeDegraded = false;
            _runtime = null;
            GlassCompositionHost.Reset();
        }

        UpdateCurrent();
    }

    /// <summary>
    /// Records a glass failure (runtime probe, per-line presenter creation or
    /// per-frame update). The first failure in a degraded episode is logged
    /// once; the capabilities are degraded so every line resolves to the
    /// material fallback and <see cref="Changed"/> lets the overlay rebuild.
    /// </summary>
    public void ReportGlassFailure(string context, Exception? exception)
    {
        if (_disposed)
        {
            return;
        }

        if (_runtimeDegraded)
        {
            return;
        }

        _runtimeDegraded = true;
        _runtime = null;
        GlassCompositionHost.Reset();
        _logFailure($"Real glass unavailable ({context}); falling back to the clean material fallback.", exception);
        UpdateCurrent();
    }

    public void Dispose()
    {
        _disposed = true;
    }

    private void RunRuntimeProbe()
    {
        MaterialRuntimeProbe result;
        try
        {
            result = _runtimeProbe();
        }
        catch (GlassCompositionUnavailableException ex)
        {
            result = new MaterialRuntimeProbe(ex.Win2DActivationReady, ex.CanvasDeviceReady, ex.CompositorReady);
            _runtimeDegraded = true;
            _logFailure("Real glass unavailable (Win2D/Composition runtime probe); falling back to the clean material fallback.", ex);
            return;
        }
        catch (Exception ex)
        {
            result = default;
            _runtimeDegraded = true;
            _logFailure("Real glass unavailable (Win2D/Composition runtime probe); falling back to the clean material fallback.", ex);
            return;
        }

        _runtime = result;
        if (!(result.Win2DActivationReady && result.CanvasDeviceReady && result.GlassCompositorAvailable))
        {
            _runtimeDegraded = true;
            _logFailure("Real glass unavailable (Win2D/Composition runtime probe returned not ready); falling back to the clean material fallback.", null);
        }
    }

    private void UpdateCurrent()
    {
        var next = Evaluate(_environment, _runtimeDegraded ? null : _runtime);
        if (next == _current)
        {
            return;
        }

        _current = next;
        Changed?.Invoke(this, EventArgs.Empty);
    }

    private MaterialEnvironment SafeDetectEnvironment()
    {
        try
        {
            return _environmentProvider();
        }
        catch (Exception ex)
        {
            _logFailure("Real glass capability detection failed; treating glass as unavailable.", ex);
            return default;
        }
    }

    private static MaterialRuntimeProbe ProbeRuntime()
    {
        GlassCompositionHost.EnsureCreated();
        return new MaterialRuntimeProbe(true, true, true);
    }

    private static void DefaultLog(string message, Exception? exception) =>
        AppLog.Error(message, exception);

    private static MaterialEnvironment DetectEnvironment() => new(
        Windows11: OperatingSystem.IsWindowsVersionAtLeast(10, 0, 22000),
        TransparencyEffectsEnabled: ReadTransparencyEffects(),
        HighContrastEnabled: SystemParameters.HighContrast,
        PowerSaverEnabled: ReadPowerSaver(),
        SelfExtractReady: ProbeSelfExtractDirectoryWritable());

    private static bool ReadTransparencyEffects()
    {
        // The setting lives at HKCU\...\Themes\Personalize\EnableTransparency;
        // a missing value means the Windows default (enabled).
        try
        {
            using var key = Registry.CurrentUser.OpenSubKey(
                @"Software\Microsoft\Windows\CurrentVersion\Themes\Personalize");
            if (key?.GetValue("EnableTransparency") is int value)
            {
                return value != 0;
            }
        }
        catch (Exception)
        {
            // Treat an unreadable registry as "no explicit opt-out".
        }

        return true;
    }

    private static bool ReadPowerSaver()
    {
        try
        {
            return GetSystemPowerStatus(out var status) && status.SystemStatusFlag == 1;
        }
        catch (Exception)
        {
            return false;
        }
    }

    private static bool ProbeSelfExtractDirectoryWritable()
    {
        // Single-file apps extract native libraries into %TEMP%\.net\<exe>\<hash>.
        // If that root cannot be created or written, Win2D's native component
        // cannot be loaded, so glass must not be attempted.
        try
        {
            var root = Path.Combine(Path.GetTempPath(), ".net");
            Directory.CreateDirectory(root);
            var probe = Path.Combine(root, $"fl-probe-{Guid.NewGuid():N}.tmp");
            using (var stream = new FileStream(probe, FileMode.CreateNew, FileAccess.Write, FileShare.None, 1, FileOptions.DeleteOnClose))
            {
                stream.WriteByte(0);
            }

            return true;
        }
        catch (Exception)
        {
            return false;
        }
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct SystemPowerStatus
    {
        public byte AcLineStatus;
        public byte BatteryFlag;
        public byte BatteryLifePercent;
        public byte SystemStatusFlag;
        public int BatteryLifeTime;
        public int BatteryFullLifeTime;
    }

    [DllImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool GetSystemPowerStatus(out SystemPowerStatus status);
}
