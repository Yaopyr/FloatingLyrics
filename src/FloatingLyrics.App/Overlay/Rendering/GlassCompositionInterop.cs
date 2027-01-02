using System.Runtime.InteropServices;
using Microsoft.Graphics.Canvas;
using Windows.UI.Composition;
using Windows.UI.Composition.Desktop;
using WinRT;

namespace FloatingLyrics.App.Overlay.Rendering;

/// <summary>
/// Low-level interop bridge between Win2D's <see cref="CanvasDevice"/>,
/// <see cref="Windows.UI.Composition"/> and Direct2D. Win2D 1.4.0's managed
/// <c>CanvasComposition</c> helper targets <c>Microsoft.UI.Composition</c>
/// (Windows App SDK), so the OS composition path is bridged here:
/// <list type="number">
/// <item><c>ICanvasResourceWrapperNative::GetNativeResource</c> hands out the
/// <c>ID2D1Device</c> behind a <see cref="CanvasDevice"/>.</item>
/// <item><c>ICompositorInterop::CreateGraphicsDevice</c> creates a
/// <c>Windows.UI.Composition.CompositionGraphicsDevice</c> for that device.</item>
/// <item><c>ICompositionDrawingSurfaceInterop::BeginDraw</c> returns an
/// <c>ID2D1DeviceContext</c>; pixels are copied into a D2D bitmap and drawn
/// with <c>DrawImage</c>, then <c>EndDraw</c> commits the update.</item>
/// </list>
/// The interface ids, vtable slots and struct layouts mirror the Windows SDK
/// 10.0.26100 headers (<c>windows.ui.composition.interop.h</c>, <c>d2d1.h</c>,
/// <c>d2d1_1.h</c>). All methods must be called on the UI thread. Every
/// returned native pointer is owned by the caller unless noted otherwise.
/// </summary>
internal static unsafe class GlassCompositionInterop
{
    // ICanvasResourceWrapperNative {5F10688D-EA55-4D55-A3B0-4DDB55C0C20A}
    private static readonly Guid IidCanvasResourceWrapperNative = new("5F10688D-EA55-4D55-A3B0-4DDB55C0C20A");

    // ID2D1Device {47dd575d-ac05-4cdd-8049-9b02cd16f44c}
    private static readonly Guid IidD2D1Device = new("47dd575d-ac05-4cdd-8049-9b02cd16f44c");

    // ID2D1DeviceContext {e8f7fe7a-191c-466d-ad95-975678bda998}
    private static readonly Guid IidD2D1DeviceContext = new("e8f7fe7a-191c-466d-ad95-975678bda998");

    // ICompositorInterop {25297D5C-3AD4-4C9C-B5CF-E36A38512330}
    private static readonly Guid IidCompositorInterop = new("25297D5C-3AD4-4C9C-B5CF-E36A38512330");

    // ICompositionDrawingSurfaceInterop {FD04E6E3-FE0C-4C3C-AB19-A07601A576EE}
    private static readonly Guid IidCompositionDrawingSurfaceInterop = new("FD04E6E3-FE0C-4C3C-AB19-A07601A576EE");

    // ICompositorDesktopInterop {29E691FA-4567-4DCA-B319-D0F207EB6807}
    private static readonly Guid IidCompositorDesktopInterop = new("29E691FA-4567-4DCA-B319-D0F207EB6807");

    // Vtable slots (IUnknown occupies 0-2).
    private const int SlotCreateGraphicsDevice = 5; // ICompositorInterop: ForHandle(3), ForSwapChain(4), CreateGraphicsDevice(5)
    private const int SlotCreateDesktopWindowTarget = 3; // ICompositorDesktopInterop: CreateDesktopWindowTarget(3)
    private const int SlotSurfaceBeginDraw = 3; // ICompositionDrawingSurfaceInterop: BeginDraw(3), EndDraw(4)
    private const int SlotSurfaceEndDraw = 4;
    private const int SlotRenderTargetSetTransform = 30; // ID2D1RenderTarget: SetTransform(30)
    private const int SlotRenderTargetDrawBitmap = 26;
    private const int SlotRenderTargetClear = 47; // ID2D1RenderTarget: Clear(47)
    private const int SlotDeviceContextCreateBitmap = 57; // first ID2D1DeviceContext own method
    private const int SlotDeviceContextDrawImage = 83; // ID2D1DeviceContext::DrawImage(83)
    private const int SlotBitmapCopyFromMemory = 10; // ID2D1Bitmap: GetFactory(3)..CopyFromMemory(10)

    private const uint DxgiFormatB8G8R8A8UNorm = 87;
    private const uint D2D1AlphaModePremultiplied = 1;
    private const uint D2D1BitmapOptionsNone = 0;
    private const uint D2D1InterpolationModeNearestNeighbor = 0;
    private const uint D2D1CompositeModeSourceCopy = 10;

    /// <summary>
    /// Returns the <c>ID2D1Device</c> behind <paramref name="device"/>. The
    /// caller owns the returned reference.
    /// </summary>
    public static IntPtr GetD2DDevice(CanvasDevice device)
    {
        ArgumentNullException.ThrowIfNull(device);
        var wrapper = QueryInterface(NativePointer(device), IidCanvasResourceWrapperNative);
        try
        {
            var iid = IidD2D1Device;
            var result = IntPtr.Zero;
            var vtbl = *(void***)wrapper;
            var getNativeResource = (delegate* unmanaged[Stdcall]<IntPtr, IntPtr, float, Guid*, IntPtr*, int>)vtbl[3];
            var hr = getNativeResource(wrapper, NativePointer(device), 96f, &iid, &result);
            if (hr != 0 || result == IntPtr.Zero)
            {
                throw new COMException($"ICanvasResourceWrapperNative.GetNativeResource(ID2D1Device) failed (hr=0x{hr:X8}).", hr);
            }

            return result;
        }
        finally
        {
            Marshal.Release(wrapper);
        }
    }

    /// <summary>Creates the composition graphics device backed by a D2D device.</summary>
    public static CompositionGraphicsDevice CreateGraphicsDevice(Compositor compositor, IntPtr d2dDevice)
    {
        ArgumentNullException.ThrowIfNull(compositor);
        var interop = QueryInterface(NativePointer(compositor), IidCompositorInterop);
        try
        {
            var result = IntPtr.Zero;
            var vtbl = *(void***)interop;
            var create = (delegate* unmanaged[Stdcall]<IntPtr, IntPtr, IntPtr*, int>)vtbl[SlotCreateGraphicsDevice];
            var hr = create(interop, d2dDevice, &result);
            if (hr != 0 || result == IntPtr.Zero)
            {
                throw new COMException($"ICompositorInterop.CreateGraphicsDevice failed (hr=0x{hr:X8}).", hr);
            }

            return MarshalInterface<CompositionGraphicsDevice>.FromAbi(result);
        }
        finally
        {
            Marshal.Release(interop);
        }
    }

    /// <summary>Attaches the compositor to a top-level window as its desktop window target.</summary>
    public static DesktopWindowTarget CreateDesktopWindowTarget(Compositor compositor, IntPtr hwnd)
    {
        ArgumentNullException.ThrowIfNull(compositor);
        var interop = QueryInterface(NativePointer(compositor), IidCompositorDesktopInterop);
        try
        {
            var result = IntPtr.Zero;
            var vtbl = *(void***)interop;
            var create = (delegate* unmanaged[Stdcall]<IntPtr, IntPtr, byte, IntPtr*, int>)vtbl[SlotCreateDesktopWindowTarget];
            var hr = create(interop, hwnd, 1, &result);
            if (hr != 0 || result == IntPtr.Zero)
            {
                throw new COMException($"ICompositorDesktopInterop.CreateDesktopWindowTarget failed (hr=0x{hr:X8}).", hr);
            }

            return MarshalInterface<DesktopWindowTarget>.FromAbi(result);
        }
        finally
        {
            Marshal.Release(interop);
        }
    }

    /// <summary>
    /// Uploads one full premultiplied BGRA32 frame into a composition drawing
    /// surface. <paramref name="bitmap"/> caches the D2D bitmap between frames
    /// and is owned by the caller (release it with <see cref="Release"/>); this
    /// method creates it on first use for the given <paramref name="width"/> /
    /// <paramref name="height"/>.
    /// </summary>
    /// <remarks>
    /// <c>BeginDraw</c> returns an update offset into the surface's backing
    /// atlas; drawing is only visible when the D2D transform is translated by
    /// that offset (the same pattern as the Windows SDK composition interop
    /// samples). Clearing to transparent first and then copying the full frame
    /// with <c>SourceCopy</c> replaces every pixel, so no stale content can
    /// remain in the updated region.
    /// </remarks>
    public static void Upload(
        CompositionDrawingSurface surface,
        ref IntPtr bitmap,
        ReadOnlySpan<byte> pixels,
        int width,
        int height)
    {
        ArgumentNullException.ThrowIfNull(surface);
        if (pixels.Length < width * height * 4)
        {
            throw new ArgumentException("The pixel buffer is smaller than the surface.", nameof(pixels));
        }

        var interop = QueryInterface(NativePointer(surface), IidCompositionDrawingSurfaceInterop);
        try
        {
            var vtbl = *(void***)interop;
            var iid = IidD2D1DeviceContext;
            var context = IntPtr.Zero;
            Point offset;
            var beginDraw = (delegate* unmanaged[Stdcall]<IntPtr, void*, Guid*, IntPtr*, Point*, int>)vtbl[SlotSurfaceBeginDraw];
            var hr = beginDraw(interop, null, &iid, &context, &offset);
            if (hr != 0 || context == IntPtr.Zero)
            {
                throw new COMException($"ICompositionDrawingSurfaceInterop.BeginDraw failed (hr=0x{hr:X8}).", hr);
            }

            try
            {
                var contextVtbl = *(void***)context;

                // Translate drawing to the update offset returned by BeginDraw.
                var transform = stackalloc float[6];
                transform[0] = 1f;
                transform[1] = 0f;
                transform[2] = 0f;
                transform[3] = 1f;
                transform[4] = offset.X;
                transform[5] = offset.Y;
                var setTransform = (delegate* unmanaged[Stdcall]<IntPtr, float*, void>)contextVtbl[SlotRenderTargetSetTransform];
                setTransform(context, transform);

                var clear = (delegate* unmanaged[Stdcall]<IntPtr, ColorF*, void>)contextVtbl[SlotRenderTargetClear];
                var transparent = new ColorF();
                clear(context, &transparent);

                if (bitmap == IntPtr.Zero)
                {
                    bitmap = CreateBitmap(context, width, height);
                }

                fixed (byte* source = pixels)
                {
                    // CopyFromMemory is an ID2D1Bitmap method: call it through the bitmap's own vtable.
                    var bitmapVtbl = *(void***)bitmap;
                    var copy = (delegate* unmanaged[Stdcall]<IntPtr, void*, void*, uint, int>)bitmapVtbl[SlotBitmapCopyFromMemory];
                    hr = copy(bitmap, null, source, (uint)(width * 4));
                    if (hr != 0)
                    {
                        throw new COMException($"ID2D1Bitmap.CopyFromMemory failed (hr=0x{hr:X8}).", hr);
                    }
                }

                var drawImage = (delegate* unmanaged[Stdcall]<IntPtr, IntPtr, void*, void*, uint, uint, void>)contextVtbl[SlotDeviceContextDrawImage];
                drawImage(context, bitmap, null, null, D2D1InterpolationModeNearestNeighbor, D2D1CompositeModeSourceCopy);
            }
            finally
            {
                var endDraw = (delegate* unmanaged[Stdcall]<IntPtr, int>)vtbl[SlotSurfaceEndDraw];
                var endHr = endDraw(interop);
                Marshal.Release(context);
                if (endHr != 0)
                {
                    throw new COMException($"ICompositionDrawingSurfaceInterop.EndDraw failed (hr=0x{endHr:X8}).", endHr);
                }
            }
        }
        finally
        {
            Marshal.Release(interop);
        }
    }

    public static void Release(IntPtr native)
    {
        if (native != IntPtr.Zero)
        {
            Marshal.Release(native);
        }
    }

    private static IntPtr CreateBitmap(IntPtr deviceContext, int width, int height)
    {
        var properties = new BitmapProperties1
        {
            PixelFormat = new PixelFormat { Format = DxgiFormatB8G8R8A8UNorm, AlphaMode = D2D1AlphaModePremultiplied },
            DpiX = 96f,
            DpiY = 96f,
            BitmapOptions = D2D1BitmapOptionsNone,
            ColorContext = IntPtr.Zero,
        };
        var bitmap = IntPtr.Zero;
        var vtbl = *(void***)deviceContext;
        var create = (delegate* unmanaged[Stdcall]<IntPtr, SizeU, void*, uint, BitmapProperties1*, IntPtr*, int>)vtbl[SlotDeviceContextCreateBitmap];
        var size = new SizeU { Width = (uint)width, Height = (uint)height };
        var hr = create(deviceContext, size, null, 0, &properties, &bitmap);
        if (hr != 0 || bitmap == IntPtr.Zero)
        {
            throw new COMException($"ID2D1DeviceContext.CreateBitmap failed (hr=0x{hr:X8}).", hr);
        }

        return bitmap;
    }

    private static IntPtr NativePointer(object winrtObject) => ((IWinRTObject)winrtObject).NativeObject.ThisPtr;

    private static IntPtr QueryInterface(IntPtr native, Guid iid)
    {
        var hr = Marshal.QueryInterface(native, in iid, out var result);
        if (hr != 0 || result == IntPtr.Zero)
        {
            throw new COMException($"QueryInterface({iid}) failed (hr=0x{hr:X8}).", hr);
        }

        return result;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct PixelFormat
    {
        public uint Format;
        public uint AlphaMode;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct BitmapProperties1
    {
        public PixelFormat PixelFormat;
        public float DpiX;
        public float DpiY;
        public uint BitmapOptions;
        public IntPtr ColorContext;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct ColorF
    {
        public float R;
        public float G;
        public float B;
        public float A;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct SizeU
    {
        public uint Width;
        public uint Height;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct Point
    {
        public int X;
        public int Y;
    }
}
