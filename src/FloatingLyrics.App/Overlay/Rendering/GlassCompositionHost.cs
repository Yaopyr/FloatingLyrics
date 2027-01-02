using System.Runtime.InteropServices;
using Microsoft.Graphics.Canvas;
using Windows.System;
using Windows.UI.Composition;

namespace FloatingLyrics.App.Overlay.Rendering;

/// <summary>
/// Raised by <see cref="GlassCompositionHost.EnsureCreated"/> when real glass
/// cannot start. The flags tell the capability service which stage failed so
/// it can degrade and fall back to the baked material.
/// </summary>
internal sealed class GlassCompositionUnavailableException : Exception
{
    public GlassCompositionUnavailableException(
        bool win2dActivationReady,
        bool canvasDeviceReady,
        bool compositorReady,
        Exception inner)
        : base($"Real glass composition host unavailable: {inner.Message}", inner)
    {
        Win2DActivationReady = win2dActivationReady;
        CanvasDeviceReady = canvasDeviceReady;
        CompositorReady = compositorReady;
    }

    public bool Win2DActivationReady { get; }

    public bool CanvasDeviceReady { get; }

    public bool CompositorReady { get; }
}

/// <summary>
/// Seam over the shared glass composition host: the capability service
/// releases the shared host when the material turns off or glass fails, and is
/// told when the shared device was lost so even idle glass lines can degrade.
/// </summary>
internal interface IGlassHostLifetime
{
    /// <summary>Releases the shared host (disposes its device, compositor and dedicated thread).</summary>
    void Release();

    /// <summary>Raised after the shared Win2D device was lost and its host released.</summary>
    event EventHandler? Invalidated;
}

/// <summary>The production <see cref="IGlassHostLifetime"/> over <see cref="GlassCompositionHost"/>.</summary>
internal sealed class GlassCompositionHostLifetime : IGlassHostLifetime
{
    public static GlassCompositionHostLifetime Instance { get; } = new();

    private GlassCompositionHostLifetime()
    {
    }

    public void Release() => GlassCompositionHost.Reset();

    public event EventHandler? Invalidated
    {
        add => GlassCompositionHost.Invalidated += value;
        remove => GlassCompositionHost.Invalidated -= value;
    }
}

/// <summary>
/// The composition resources shared by every glass line: one Win2D
/// <see cref="CanvasDevice"/>, one <see cref="Compositor"/> and one
/// <see cref="CompositionGraphicsDevice"/>. They are created lazily on the
/// first request (an active material on a capable environment), so Standard-only
/// users and fallback systems never pay for the extra GPU device or the
/// dedicated composition thread, and they are reused across lines and songs.
/// <see cref="Reset"/> and a lost device dispose every shared resource (device,
/// compositor, graphics device and dispatcher queue thread) so turning the
/// material off or degrading releases them; a later activation recreates the
/// host from scratch. Every composition object is agile: the compositor itself
/// is created on a dedicated DispatcherQueue thread (required by the
/// composition runtime) and then used from the UI thread, as validated by the
/// Windows probe.
/// </summary>
internal sealed class GlassCompositionHost : IDisposable
{
    private static readonly object Gate = new();
    private static GlassCompositionHost? _shared;
    private static GlassCompositionUnavailableException? _failure;
    private static bool _attempted;

    // Incremented whenever the shared host is released or lost. Presenters
    // capture the generation they were built on; once it moves on they refuse
    // to present so the overlay rebuilds every line as the clean material
    // fallback instead of drawing a dead surface.
    private static int _generation;

    private readonly DispatcherQueueController _dispatcherController;

    private GlassCompositionHost(
        CanvasDevice device,
        Compositor compositor,
        CompositionGraphicsDevice graphicsDevice,
        DispatcherQueueController dispatcherController)
    {
        Device = device;
        Compositor = compositor;
        GraphicsDevice = graphicsDevice;
        _dispatcherController = dispatcherController;
    }

    /// <summary>
    /// Raised after a lost <see cref="CanvasDevice"/> invalidated the shared
    /// host. The lost host's resources are already disposed and the generation
    /// is already bumped when listeners run; the capability service turns this
    /// into a degradation so idle glass lines rebuild as the material fallback
    /// without waiting for a next <c>Present</c>.
    /// </summary>
    internal static event EventHandler? Invalidated;

    public CanvasDevice Device { get; }

    public Compositor Compositor { get; }

    public CompositionGraphicsDevice GraphicsDevice { get; }

    /// <summary>
    /// Current device generation; a presenter built on an older generation
    /// must stop presenting because the Win2D device behind it was lost or the
    /// shared host was released.
    /// </summary>
    public static int Generation
    {
        get
        {
            lock (Gate)
            {
                return _generation;
            }
        }
    }

    /// <summary>
    /// True while <paramref name="generation"/> is still the live generation
    /// and a shared host exists.
    /// </summary>
    public static bool IsGenerationCurrent(int generation)
    {
        lock (Gate)
        {
            return _shared is not null && _generation == generation;
        }
    }

    /// <summary>
    /// Returns the shared host, creating it on first use. A failed attempt is
    /// remembered and rethrown until <see cref="Reset"/> clears it (the
    /// capability service retries after the material was turned off).
    /// </summary>
    public static GlassCompositionHost EnsureCreated()
    {
        lock (Gate)
        {
            if (_shared is not null)
            {
                return _shared;
            }

            if (_attempted && _failure is not null)
            {
                throw _failure;
            }

            _attempted = true;
            try
            {
                _shared = Create();
                _failure = null;
                return _shared;
            }
            catch (GlassCompositionUnavailableException ex)
            {
                _failure = ex;
                throw;
            }
            catch (Exception ex)
            {
                var wrapped = new GlassCompositionUnavailableException(false, false, false, ex);
                _failure = wrapped;
                throw wrapped;
            }
        }
    }

    /// <summary>
    /// Releases the shared host and forgets a failed attempt, so the next
    /// request creates a fresh device/compositor/thread and probes again. The
    /// generation is bumped so any presenter still built on the old host
    /// refuses to present. Does not raise <see cref="Invalidated"/>: a
    /// deliberate release (material turned off) is not a device failure.
    /// </summary>
    public static void Reset()
    {
        GlassCompositionHost? old;
        lock (Gate)
        {
            old = _shared;
            _shared = null;
            _attempted = false;
            _failure = null;
            _generation++;
        }

        if (old is not null)
        {
            DisposeResources(old);
        }
    }

    private static GlassCompositionHost Create()
    {
        CanvasDevice device;
        try
        {
            device = CanvasDevice.GetSharedDevice();
        }
        catch (Exception ex)
        {
            throw new GlassCompositionUnavailableException(false, false, false, ex);
        }

        // A lost device (driver reset, adapter change, session switch) makes
        // every surface built on it invalid: release the lost host's
        // resources, forget it so a later activation rebuilds from scratch, and
        // notify listeners so existing glass lines degrade even when idle.
        device.DeviceLost += OnDeviceLost;

        IntPtr d2dDevice = IntPtr.Zero;
        DispatcherQueueController? controller = null;
        Compositor? compositor = null;
        try
        {
            try
            {
                d2dDevice = GlassCompositionInterop.GetD2DDevice(device);
            }
            catch (Exception ex)
            {
                throw new GlassCompositionUnavailableException(true, false, false, ex);
            }

            try
            {
                (controller, compositor) = CreateCompositor();
            }
            catch (Exception ex)
            {
                throw new GlassCompositionUnavailableException(true, true, false, ex);
            }

            try
            {
                var graphicsDevice = GlassCompositionInterop.CreateGraphicsDevice(compositor, d2dDevice);
                return new GlassCompositionHost(device, compositor, graphicsDevice, controller);
            }
            catch (Exception ex)
            {
                throw new GlassCompositionUnavailableException(true, true, false, ex);
            }
        }
        catch
        {
            // A partially created host must not leak its device, compositor or
            // dedicated thread when the probe reports glass as unavailable.
            try
            {
                device.DeviceLost -= OnDeviceLost;
            }
            catch (Exception)
            {
                // Best-effort cleanup of a failed probe.
            }

            DisposeQuietly(compositor);
            ShutdownDispatcher(controller);

            try
            {
                device.Dispose();
            }
            catch (Exception)
            {
                // Best-effort cleanup of a failed probe.
            }

            throw;
        }
        finally
        {
            GlassCompositionInterop.Release(d2dDevice);
        }
    }

    private static void OnDeviceLost(CanvasDevice sender, object args)
    {
        GlassCompositionHost? lost = null;
        EventHandler? invalidated;
        lock (Gate)
        {
            if (!ReferenceEquals(_shared?.Device, sender))
            {
                return;
            }

            lost = _shared;
            _shared = null;
            _attempted = false;
            _failure = null;
            _generation++;
            invalidated = Invalidated;
        }

        // Release the lost host's compositor and dedicated thread outside the
        // lock, then let listeners (the capability service) degrade the
        // material so every glass line rebuilds as the clean fallback.
        if (lost is not null)
        {
            DisposeResources(lost);
        }

        invalidated?.Invoke(null, EventArgs.Empty);
    }

    private static void DisposeResources(GlassCompositionHost host)
    {
        try
        {
            host.Device.DeviceLost -= OnDeviceLost;
        }
        catch (Exception)
        {
            // The device may already be gone (session shutdown, lost device).
        }

        DisposeQuietly(host.GraphicsDevice);
        DisposeQuietly(host.Compositor);

        ShutdownDispatcher(host._dispatcherController);

        try
        {
            host.Device.Dispose();
        }
        catch (Exception)
        {
            // Disposing a lost Win2D device is best effort; GetSharedDevice
            // creates a fresh device on the next probe either way.
        }
    }

    private static void ShutdownDispatcher(DispatcherQueueController? controller)
    {
        if (controller is null)
        {
            return;
        }

        try
        {
            // Windows.System.DispatcherQueueController only exposes the async
            // shutdown; starting it releases the dedicated composition thread.
            _ = controller.ShutdownQueueAsync();
        }
        catch (Exception)
        {
            // The composition thread may already have shut down.
        }
    }

    private static void DisposeQuietly(object? value)
    {
        try
        {
            if (value is IDisposable disposable)
            {
                disposable.Dispose();
            }
        }
        catch (Exception)
        {
            // Individual composition objects may already be torn down; the
            // rest of the host must still be released.
        }
    }

    private static (DispatcherQueueController Controller, Compositor Compositor) CreateCompositor()
    {
        var controller = DispatcherQueueController.CreateOnDedicatedThread();
        Compositor? compositor = null;
        Exception? error = null;
        using var done = new ManualResetEventSlim(false);
        if (!controller.DispatcherQueue.TryEnqueue(() =>
            {
                try
                {
                    compositor = new Compositor();
                }
                catch (Exception ex)
                {
                    error = ex;
                }
                finally
                {
                    done.Set();
                }
            }))
        {
            throw new InvalidOperationException("The composition thread rejected the compositor request.");
        }

        if (!done.Wait(5000) || compositor is null)
        {
            throw new InvalidOperationException("The composition thread did not create a compositor.", error);
        }

        return (controller, compositor);
    }

    public void Dispose()
    {
        // The shared host is owned statically; surface and window resources are
        // owned and released per line by CompositionGlassPresenter, while
        // Reset/lost-device disposal releases the shared device, compositor and
        // dedicated thread.
    }
}
