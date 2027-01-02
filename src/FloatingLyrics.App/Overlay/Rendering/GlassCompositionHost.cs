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
/// The composition resources shared by every glass line: one Win2D
/// <see cref="CanvasDevice"/>, one <see cref="Compositor"/> and one
/// <see cref="CompositionGraphicsDevice"/>. They are created lazily on the
/// first request (an active material), so Standard-only users never pay for
/// the extra GPU device, and they are reused across lines and songs. Every
/// composition object is agile: the compositor itself is created on a
/// dedicated DispatcherQueue thread (required by the composition runtime) and
/// then used from the UI thread, as validated by the Windows probe.
/// </summary>
internal sealed class GlassCompositionHost : IDisposable
{
    private static readonly object Gate = new();
    private static GlassCompositionHost? _shared;
    private static GlassCompositionUnavailableException? _failure;
    private static bool _attempted;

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

    public CanvasDevice Device { get; }

    public Compositor Compositor { get; }

    public CompositionGraphicsDevice GraphicsDevice { get; }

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

    /// <summary>Forgets a failed attempt so the next request probes again.</summary>
    public static void Reset()
    {
        lock (Gate)
        {
            _attempted = false;
            _failure = null;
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

        var d2dDevice = IntPtr.Zero;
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

            DispatcherQueueController controller;
            Compositor compositor;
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
        finally
        {
            GlassCompositionInterop.Release(d2dDevice);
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
        // The shared host lives for the process lifetime; surface and window
        // resources are owned and released per line by CompositionGlassPresenter.
    }
}
