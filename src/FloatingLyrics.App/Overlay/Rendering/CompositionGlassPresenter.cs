using System.ComponentModel;
using System.Numerics;
using System.Runtime.InteropServices;
using FloatingLyrics.Core.Materials;
using FloatingLyrics.Core.Placement;
using Microsoft.Graphics.Canvas;
using Microsoft.Graphics.Canvas.Effects;
using Windows.Graphics;
using Windows.Graphics.DirectX;
using Windows.UI.Composition;
using Windows.UI.Composition.Desktop;

namespace FloatingLyrics.App.Overlay.Rendering;

/// <summary>
/// Per-line desktop presenter for real host-backdrop glass (ADR-0014). Each
/// line owns one click-through, never-activating topmost popup window whose
/// content is a composition visual tree:
/// <list type="bullet">
/// <item>Bottom: the live DWM-blurred desktop behind the window
/// (<c>HostBackdropBrush</c>) wrapped in the neutral Win2D fill graph — extra
/// Gaussian blur plus the luminosity lift and frosted matte transfer (see
/// <see cref="GlassFillEffectFactory"/>) — and masked by the per-frame white
/// fill mask uploaded from <see cref="LineCompositor.RenderGlass"/>.</item>
/// <item>Top: the per-frame shell overlay (outer stroke, glow, tint/haze,
/// directional clear-coat highlight, inner edge refraction, chromatic
/// dispersion fringe, colour-only grain) as a straight alpha-composited
/// surface on the same target; the per-glyph colour therefore lives in the
/// overlay and the fill graph stays neutral, so the tint is never applied
/// twice.</item>
/// </list>
/// The compositor, Win2D device and graphics device are shared lazily through
/// <see cref="GlassCompositionHost"/>; the two drawing surfaces, the D2D
/// bitmaps and the window are per line and released on <see cref="Dispose"/>.
/// The surface pixels are the same device-pixel grid the software compositor
/// uses and the surface brush stretches each surface over the whole window, so
/// the mask and overlay stay pixel-aligned at any DPI (validated at 120 DPI).
/// All methods must be called on the UI thread.
/// </summary>
public sealed class CompositionGlassPresenter : IGlassLayerPresenter
{
    private const int WsPopup = unchecked((int)0x80000000);
    private const int WsExTopmost = 0x00000008;
    private const int WsExTransparent = 0x00000020;
    private const int WsExToolWindow = 0x00000080;
    private const int WsExNoActivate = 0x08000000;
    private const int WsExNoRedirectionBitmap = 0x00200000;
    private const int SwShowNoActivate = 4;
    private const int SwHide = 0;
    private const int SwpNoSize = 0x0001;
    private const int SwpNoMove = 0x0002;
    private const int SwpNoZOrder = 0x0004;
    private const int SwpNoActivate = 0x0010;
    private const int DwmwaUseHostBackdropBrush = 17;
    private const int ErrorClassAlreadyExists = 1410;

    private const string ClassName = "FloatingLyrics.Overlay.Glass";

    private static readonly WndProcDelegate WndProc = DefWindowProcW;
    private static bool _classRegistered;
    private static readonly IntPtr HwndTopmost = new(-1);

    private readonly int _pixelWidth;
    private readonly int _pixelHeight;
    private readonly byte[] _maskBuffer;
    private readonly byte[] _overlayBuffer;
    private readonly int _hostGeneration;

    private Compositor _compositor;
    private IntPtr _hwnd;
    private DesktopWindowTarget? _target;
    private ContainerVisual? _root;
    private SpriteVisual? _glassVisual;
    private SpriteVisual? _overlayVisual;
    private CompositionDrawingSurface? _maskSurface;
    private CompositionDrawingSurface? _overlaySurface;
    private CompositionSurfaceBrush? _maskBrush;
    private CompositionSurfaceBrush? _overlayBrush;
    private CompositionEffectBrush? _effectBrush;
    private CompositionBackdropBrush? _hostBackdropBrush;
    private CompositionMaskBrush? _glassMaskBrush;
    private IntPtr _maskBitmap;
    private IntPtr _overlayBitmap;
    private PixelRect _bounds;
    private double _opacity = double.NaN;
    private bool _hasBounds;
    private bool _shown;
    private bool _disposed;

    /// <summary>
    /// Creates the window, surfaces and effect graph for one glass line.
    /// Throws when the desktop cannot host host-backdrop composition (the
    /// caller degrades to the material fallback); nothing is leaked then.
    /// </summary>
    public CompositionGlassPresenter(int pixelWidth, int pixelHeight, GlyphMaterialRecipe recipe)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(pixelWidth, 1);
        ArgumentOutOfRangeException.ThrowIfLessThan(pixelHeight, 1);

        _pixelWidth = pixelWidth;
        _pixelHeight = pixelHeight;
        _maskBuffer = new byte[pixelWidth * pixelHeight * 4];
        _overlayBuffer = new byte[pixelWidth * pixelHeight * 4];

        var host = GlassCompositionHost.EnsureCreated();
        _compositor = host.Compositor;
        _hostGeneration = GlassCompositionHost.Generation;

        try
        {
            CreateWindow(pixelWidth, pixelHeight);
            CreateVisualTree(host, recipe);
        }
        catch
        {
            Dispose();
            throw;
        }
    }

    /// <inheritdoc />
    public int PixelWidth => _pixelWidth;

    /// <inheritdoc />
    public int PixelHeight => _pixelHeight;

    /// <summary>Top-down premultiplied BGRA32 shell overlay buffer the compositor draws into.</summary>
    public Span<byte> FrameBuffer => _overlayBuffer;

    /// <summary>Top-down premultiplied BGRA32 white fill mask buffer the compositor draws into.</summary>
    public Span<byte> MaskBuffer => _maskBuffer;

    /// <summary>Screen bounds the presenter was last placed at.</summary>
    internal PixelRect Bounds => _bounds;

    /// <summary>Layer opacity last applied to the visual tree.</summary>
    internal double Opacity => _opacity;

    /// <summary>Native window handle of the glass window, for diagnostics.</summary>
    internal IntPtr Handle => _hwnd;

    /// <summary>
    /// Places the window at <paramref name="bounds"/> (physical pixels), applies
    /// the combined layer opacity to the whole visual tree and uploads the
    /// current mask and overlay buffers to their composition surfaces. Called
    /// only after a frame was re-rendered; a static line never reaches here, so
    /// static lines do not re-upload.
    /// </summary>
    public void Present(PixelRect bounds, double opacity)
    {
        if (_disposed || _hwnd == IntPtr.Zero)
        {
            return;
        }

        // A lost Win2D device invalidates the surfaces uploaded here. Throwing
        // lets the overlay report the failure once and rebuild every glass
        // line as the clean material fallback instead of presenting a dead frame.
        if (!GlassCompositionHost.IsGenerationCurrent(_hostGeneration))
        {
            throw new InvalidOperationException("The shared Win2D device was lost; the glass line must be rebuilt.");
        }

        if (!_hasBounds || bounds != _bounds)
        {
            if (!SetWindowPos(
                    _hwnd,
                    HwndTopmost,
                    (int)Math.Round(bounds.X),
                    (int)Math.Round(bounds.Y),
                    _pixelWidth,
                    _pixelHeight,
                    SwpNoActivate | SwpNoZOrder))
            {
                throw new Win32Exception(Marshal.GetLastWin32Error(), "SetWindowPos failed for the glass window.");
            }

            _bounds = bounds;
            _hasBounds = true;
        }

        var clamped = (float)Math.Clamp(opacity, 0, 1);
        if (double.IsNaN(_opacity) || Math.Abs(clamped - _opacity) > 1e-4)
        {
            _root!.Opacity = clamped;
            _opacity = clamped;
        }

        GlassCompositionInterop.Upload(_maskSurface!, ref _maskBitmap, _maskBuffer, _pixelWidth, _pixelHeight);
        GlassCompositionInterop.Upload(_overlaySurface!, ref _overlayBitmap, _overlayBuffer, _pixelWidth, _pixelHeight);
    }

    public void Show()
    {
        if (_disposed || _hwnd == IntPtr.Zero)
        {
            return;
        }

        ShowWindow(_hwnd, SwShowNoActivate);
        _shown = true;
    }

    public void Hide()
    {
        if (_disposed || _hwnd == IntPtr.Zero)
        {
            return;
        }

        ShowWindow(_hwnd, SwHide);
        _shown = false;
    }

    public void BringToTop()
    {
        // Same contract as the layered presenter: only an already shown window
        // is re-asserted, without moving, resizing or activating it.
        if (_disposed || !_shown || _hwnd == IntPtr.Zero)
        {
            return;
        }

        SetWindowPos(_hwnd, HwndTopmost, 0, 0, 0, 0, SwpNoMove | SwpNoSize | SwpNoActivate);
    }

    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;

        try
        {
            if (_target is not null)
            {
                _target.Root = null;
            }
        }
        catch (Exception)
        {
            // The composition target may already be gone (session shutdown).
        }

        if (_hwnd != IntPtr.Zero)
        {
            try
            {
                DestroyWindow(_hwnd);
            }
            catch (Exception)
            {
                // Best-effort window teardown.
            }

            _hwnd = IntPtr.Zero;
        }

        DisposeCompositionObject(_glassVisual);
        DisposeCompositionObject(_overlayVisual);
        DisposeCompositionObject(_glassMaskBrush);
        DisposeCompositionObject(_effectBrush);
        DisposeCompositionObject(_hostBackdropBrush);
        DisposeCompositionObject(_maskBrush);
        DisposeCompositionObject(_overlayBrush);
        DisposeCompositionObject(_maskSurface);
        DisposeCompositionObject(_overlaySurface);
        DisposeCompositionObject(_root);
        DisposeCompositionObject(_target);
        _glassVisual = null;
        _overlayVisual = null;
        _glassMaskBrush = null;
        _effectBrush = null;
        _hostBackdropBrush = null;
        _maskBrush = null;
        _overlayBrush = null;
        _maskSurface = null;
        _overlaySurface = null;
        _root = null;
        _target = null;

        GlassCompositionInterop.Release(_maskBitmap);
        GlassCompositionInterop.Release(_overlayBitmap);
        _maskBitmap = IntPtr.Zero;
        _overlayBitmap = IntPtr.Zero;
        _shown = false;
        _hasBounds = false;
    }

    private static void DisposeCompositionObject(object? value)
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
            // Individual composition objects may already be torn down with the
            // compositor; releasing the rest must still continue.
        }
    }

    private void CreateWindow(int pixelWidth, int pixelHeight)
    {
        EnsureClassRegistered();
        _hwnd = CreateWindowExW(
            WsExNoRedirectionBitmap | WsExTopmost | WsExToolWindow | WsExNoActivate | WsExTransparent,
            ClassName,
            "FloatingLyrics",
            WsPopup,
            0,
            0,
            pixelWidth,
            pixelHeight,
            IntPtr.Zero,
            IntPtr.Zero,
            GetModuleHandleW(null),
            IntPtr.Zero);
        if (_hwnd == IntPtr.Zero)
        {
            throw new Win32Exception(Marshal.GetLastWin32Error(), "CreateWindowEx failed for the glass window.");
        }

        // The host backdrop brush is what turns the DWM backdrop behind this
        // window into the live blurred desktop. Without the window attribute
        // the window has no backdrop at all, so treat that as a hard failure
        // and let the caller fall back to the baked material.
        var enabled = 1;
        var hr = DwmSetWindowAttribute(_hwnd, DwmwaUseHostBackdropBrush, ref enabled, sizeof(int));
        if (hr != 0)
        {
            throw new InvalidOperationException(
                $"DWMWA_USE_HOSTBACKDROPBRUSH could not be enabled (hr=0x{hr:X8}).");
        }
    }

    private void CreateVisualTree(GlassCompositionHost host, GlyphMaterialRecipe recipe)
    {
        var compositor = _compositor;
        var graphicsDevice = host.GraphicsDevice;

        _target = GlassCompositionInterop.CreateDesktopWindowTarget(compositor, _hwnd);
        _root = compositor.CreateContainerVisual();
        _root.RelativeSizeAdjustment = Vector2.One;
        _target.Root = _root;

        _maskSurface = graphicsDevice.CreateDrawingSurface2(
            new SizeInt32(_pixelWidth, _pixelHeight),
            DirectXPixelFormat.B8G8R8A8UIntNormalized,
            DirectXAlphaMode.Premultiplied);
        _overlaySurface = graphicsDevice.CreateDrawingSurface2(
            new SizeInt32(_pixelWidth, _pixelHeight),
            DirectXPixelFormat.B8G8R8A8UIntNormalized,
            DirectXAlphaMode.Premultiplied);

        // Fill: live host backdrop -> Win2D effect (extra blur + luminosity) -> glyph mask.
        var effectPlan = GlassEffectParameters.FromRecipe(recipe);
        var effect = GlassFillEffectFactory.Create(effectPlan);
        _hostBackdropBrush = compositor.CreateHostBackdropBrush();
        _effectBrush = compositor.CreateEffectFactory(effect).CreateBrush();
        _effectBrush.SetSourceParameter(GlassFillEffectFactory.SourceParameterName, _hostBackdropBrush);

        _maskBrush = compositor.CreateSurfaceBrush(_maskSurface);
        _maskBrush.Stretch = CompositionStretch.Fill;
        _glassMaskBrush = compositor.CreateMaskBrush();
        _glassMaskBrush.Source = _effectBrush;
        _glassMaskBrush.Mask = _maskBrush;

        _glassVisual = compositor.CreateSpriteVisual();
        _glassVisual.RelativeSizeAdjustment = Vector2.One;
        _glassVisual.Brush = _glassMaskBrush;
        _root.Children.InsertAtTop(_glassVisual);

        // Overlay: shell tint/highlight/stroke/glow/grain, alpha-composited above the glass.
        _overlayBrush = compositor.CreateSurfaceBrush(_overlaySurface);
        _overlayBrush.Stretch = CompositionStretch.Fill;
        _overlayVisual = compositor.CreateSpriteVisual();
        _overlayVisual.RelativeSizeAdjustment = Vector2.One;
        _overlayVisual.Brush = _overlayBrush;
        _root.Children.InsertAtTop(_overlayVisual);
    }

    private static void EnsureClassRegistered()
    {
        if (_classRegistered)
        {
            return;
        }

        var windowClass = new WindowClassEx
        {
            Size = (uint)Marshal.SizeOf<WindowClassEx>(),
            Instance = GetModuleHandleW(null),
            Proc = Marshal.GetFunctionPointerForDelegate(WndProc),
            ClassName = ClassName,
        };
        if (RegisterClassExW(ref windowClass) == 0)
        {
            var error = Marshal.GetLastWin32Error();
            if (error != ErrorClassAlreadyExists)
            {
                throw new Win32Exception(error, "RegisterClassEx failed for the glass window.");
            }
        }

        _classRegistered = true;
    }

    private delegate IntPtr WndProcDelegate(IntPtr hWnd, uint message, IntPtr wParam, IntPtr lParam);

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct WindowClassEx
    {
        public uint Size;
        public uint Style;
        public IntPtr Proc;
        public int ClassExtra;
        public int WindowExtra;
        public IntPtr Instance;
        public IntPtr Icon;
        public IntPtr Cursor;
        public IntPtr Background;
        public string? MenuName;
        public string ClassName;
        public IntPtr IconSmall;
    }

    [DllImport("user32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern ushort RegisterClassExW(ref WindowClassEx windowClass);

    [DllImport("user32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern IntPtr CreateWindowExW(
        int extendedStyle,
        string className,
        string windowName,
        int style,
        int x,
        int y,
        int width,
        int height,
        IntPtr parent,
        IntPtr menu,
        IntPtr instance,
        IntPtr parameter);

    [DllImport("user32.dll")]
    private static extern IntPtr DefWindowProcW(IntPtr hWnd, uint message, IntPtr wParam, IntPtr lParam);

    [DllImport("user32.dll", SetLastError = true)]
    private static extern bool DestroyWindow(IntPtr hWnd);

    [DllImport("user32.dll")]
    private static extern bool ShowWindow(IntPtr hWnd, int command);

    [DllImport("user32.dll", SetLastError = true)]
    private static extern bool SetWindowPos(
        IntPtr hWnd,
        IntPtr insertAfter,
        int x,
        int y,
        int width,
        int height,
        uint flags);

    [DllImport("dwmapi.dll")]
    private static extern int DwmSetWindowAttribute(IntPtr hwnd, int attribute, ref int value, int size);

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode)]
    private static extern IntPtr GetModuleHandleW(string? moduleName);
}
