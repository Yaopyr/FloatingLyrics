using System.ComponentModel;
using System.Runtime.InteropServices;
using FloatingLyrics.Core.Placement;

namespace FloatingLyrics.App.Overlay.Rendering;

/// <summary>
/// Hosts a <see cref="LineRenderSurface"/> in a real Win32 layered window and
/// presents every frame with <c>UpdateLayeredWindow</c> from a top-down 32bpp
/// DIB section. The DIB is created at construction and exposed as
/// <see cref="FrameBuffer"/>, so the compositor draws straight into the pixels
/// the window shows. This is the measured low-memory replacement for a
/// transparent WPF window: no render target, no visual tree and no managed
/// frame copy. All methods must be called on the UI thread.
/// </summary>
public sealed unsafe class Win32LayerPresenter : ILayerPresenter
{
    private const int WsPopup = unchecked((int)0x80000000);
    private const int WsExLayered = 0x00080000;
    private const int WsExTransparent = 0x00000020;
    private const int WsExToolWindow = 0x00000080;
    private const int WsExTopmost = 0x00000008;
    private const int WsExNoActivate = 0x08000000;
    private const int WsExNoRedirectionBitmap = 0x00200000;
    private const int SwShowNoActivate = 4;
    private const int SwHide = 0;
    private const int SwpNoSize = 0x0001;
    private const int SwpNoMove = 0x0002;
    private const int SwpNoActivate = 0x0010;
    private const uint UlwAlpha = 0x00000002;
    private const byte AcSrcOver = 0x00;
    private const byte AcSrcAlpha = 0x01;
    private const uint BiRgb = 0;
    private const uint DibRgbColors = 0;
    private const int ErrorClassAlreadyExists = 1410;

    private const string ClassName = "FloatingLyrics.Overlay.Layer";

    private static readonly WndProcDelegate WndProc = DefWindowProcW;
    private static bool _classRegistered;

    private static readonly IntPtr HwndTopmost = new(-1);

    private readonly IntPtr _hwnd;
    private readonly IntPtr _screenDc;
    private readonly IntPtr _memDc;
    private IntPtr _dib;
    private IntPtr _oldBitmap;
    private IntPtr _bits;
    private readonly int _width;
    private readonly int _height;
    private bool _shown;
    private bool _disposed;

    public Win32LayerPresenter(int pixelWidth, int pixelHeight)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(pixelWidth, 1);
        ArgumentOutOfRangeException.ThrowIfLessThan(pixelHeight, 1);

        _width = pixelWidth;
        _height = pixelHeight;
        EnsureClassRegistered();

        _hwnd = CreateWindowExW(
            WsExLayered | WsExTransparent | WsExToolWindow | WsExTopmost
                | WsExNoActivate | WsExNoRedirectionBitmap,
            ClassName,
            "FloatingLyrics",
            WsPopup,
            0,
            0,
            1,
            1,
            IntPtr.Zero,
            IntPtr.Zero,
            GetModuleHandleW(null),
            IntPtr.Zero);
        if (_hwnd == IntPtr.Zero)
        {
            throw new Win32Exception(Marshal.GetLastWin32Error(), "CreateWindowEx failed");
        }

        _screenDc = GetDC(IntPtr.Zero);
        _memDc = CreateCompatibleDC(_screenDc);
        if (_screenDc == IntPtr.Zero || _memDc == IntPtr.Zero)
        {
            var error = Marshal.GetLastWin32Error();
            ReleaseNativeResources();
            throw new Win32Exception(error, "Could not create the layered window DCs");
        }

        try
        {
            EnsureDib();
        }
        catch
        {
            ReleaseNativeResources();
            throw;
        }
    }

    /// <summary>
    /// Top-down 32bpp premultiplied BGRA pixels of the DIB the window shows.
    /// The compositor draws directly into this span.
    /// </summary>
    public Span<byte> FrameBuffer =>
        _bits == IntPtr.Zero ? Span<byte>.Empty : new Span<byte>((void*)_bits, _width * _height * 4);

    public void Present(PixelRect bounds, double opacity)
    {
        if (_disposed || _bits == IntPtr.Zero)
        {
            return;
        }

        var destination = new NativePoint
        {
            X = (int)Math.Round(bounds.X),
            Y = (int)Math.Round(bounds.Y),
        };
        var size = new NativeSize { Cx = _width, Cy = _height };
        var source = new NativePoint { X = 0, Y = 0 };
        var blend = new BlendFunction
        {
            BlendOp = AcSrcOver,
            BlendFlags = 0,
            SourceConstantAlpha = (byte)Math.Clamp((int)Math.Round(opacity * 255), 0, 255),
            AlphaFormat = AcSrcAlpha,
        };

        if (!UpdateLayeredWindow(
                _hwnd,
                _screenDc,
                ref destination,
                ref size,
                _memDc,
                ref source,
                0,
                ref blend,
                UlwAlpha))
        {
            throw new Win32Exception(Marshal.GetLastWin32Error(), "UpdateLayeredWindow failed");
        }
    }

    public void Show()
    {
        if (!_disposed)
        {
            ShowWindow(_hwnd, SwShowNoActivate);
            _shown = true;
        }
    }

    public void Hide()
    {
        if (!_disposed)
        {
            ShowWindow(_hwnd, SwHide);
            _shown = false;
        }
    }

    public void BringToTop()
    {
        // Deliberately no SWP_SHOWWINDOW or SetForegroundWindow: only an already
        // shown window is re-asserted, so a user-hidden surface stays hidden and
        // the foreground app keeps focus.
        if (_disposed || !_shown)
        {
            return;
        }

        SetWindowPos(
            _hwnd,
            HwndTopmost,
            0,
            0,
            0,
            0,
            SwpNoMove | SwpNoSize | SwpNoActivate);
    }

    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        ReleaseNativeResources();
    }

    private void EnsureDib()
    {
        ReleaseDib();
        var info = new BitmapInfo
        {
            Header = new BitmapInfoHeader
            {
                Size = (uint)Marshal.SizeOf<BitmapInfoHeader>(),
                Width = _width,

                // Negative height means a top-down DIB, matching the compositor.
                Height = -_height,
                Planes = 1,
                BitCount = 32,
                Compression = BiRgb,
            },
        };
        _dib = CreateDIBSection(_memDc, ref info, DibRgbColors, out _bits, IntPtr.Zero, 0);
        if (_dib == IntPtr.Zero || _bits == IntPtr.Zero)
        {
            throw new Win32Exception(Marshal.GetLastWin32Error(), "CreateDIBSection failed");
        }

        _oldBitmap = SelectObject(_memDc, _dib);
    }

    private void ReleaseDib()
    {
        if (_memDc != IntPtr.Zero && _oldBitmap != IntPtr.Zero)
        {
            SelectObject(_memDc, _oldBitmap);
            _oldBitmap = IntPtr.Zero;
        }

        if (_dib != IntPtr.Zero)
        {
            DeleteObject(_dib);
            _dib = IntPtr.Zero;
        }

        _bits = IntPtr.Zero;
    }

    private void ReleaseNativeResources()
    {
        ReleaseDib();

        if (_memDc != IntPtr.Zero)
        {
            DeleteDC(_memDc);
        }

        if (_screenDc != IntPtr.Zero)
        {
            ReleaseDC(IntPtr.Zero, _screenDc);
        }

        if (_hwnd != IntPtr.Zero)
        {
            DestroyWindow(_hwnd);
        }
    }

    private static void EnsureClassRegistered()
    {
        if (_classRegistered)
        {
            return;
        }

        var windowClass = new WindowClass
        {
            Instance = GetModuleHandleW(null),
            Proc = Marshal.GetFunctionPointerForDelegate(WndProc),
            ClassName = ClassName,
        };
        if (RegisterClassW(ref windowClass) == 0)
        {
            var error = Marshal.GetLastWin32Error();
            if (error != ErrorClassAlreadyExists)
            {
                throw new Win32Exception(error, "RegisterClass failed");
            }
        }

        _classRegistered = true;
    }

    private delegate IntPtr WndProcDelegate(IntPtr hWnd, uint message, IntPtr wParam, IntPtr lParam);

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct WindowClass
    {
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
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct BitmapInfoHeader
    {
        public uint Size;
        public int Width;
        public int Height;
        public ushort Planes;
        public ushort BitCount;
        public uint Compression;
        public uint SizeImage;
        public int XPelsPerMeter;
        public int YPelsPerMeter;
        public uint ClrUsed;
        public uint ClrImportant;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct BitmapInfo
    {
        public BitmapInfoHeader Header;
        public uint Colors;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct NativePoint
    {
        public int X;
        public int Y;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct NativeSize
    {
        public int Cx;
        public int Cy;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct BlendFunction
    {
        public byte BlendOp;
        public byte BlendFlags;
        public byte SourceConstantAlpha;
        public byte AlphaFormat;
    }

    [DllImport("user32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern ushort RegisterClassW(ref WindowClass windowClass);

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

    [DllImport("user32.dll", SetLastError = true)]
    private static extern IntPtr DefWindowProcW(IntPtr hWnd, uint message, IntPtr wParam, IntPtr lParam);

    [DllImport("user32.dll", SetLastError = true)]
    private static extern bool DestroyWindow(IntPtr hWnd);

    [DllImport("user32.dll")]
    private static extern bool ShowWindow(IntPtr hWnd, int command);

    [DllImport("user32.dll", SetLastError = true)]
    private static extern bool SetWindowPos(
        IntPtr hWnd,
        IntPtr hWndInsertAfter,
        int x,
        int y,
        int cx,
        int cy,
        uint flags);

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode)]
    private static extern IntPtr GetModuleHandleW(string? moduleName);

    [DllImport("user32.dll")]
    private static extern IntPtr GetDC(IntPtr hWnd);

    [DllImport("user32.dll")]
    private static extern int ReleaseDC(IntPtr hWnd, IntPtr hdc);

    [DllImport("gdi32.dll")]
    private static extern IntPtr CreateCompatibleDC(IntPtr hdc);

    [DllImport("gdi32.dll")]
    private static extern bool DeleteDC(IntPtr hdc);

    [DllImport("gdi32.dll", SetLastError = true)]
    private static extern IntPtr CreateDIBSection(
        IntPtr hdc,
        ref BitmapInfo info,
        uint usage,
        out IntPtr bits,
        IntPtr section,
        uint offset);

    [DllImport("gdi32.dll")]
    private static extern IntPtr SelectObject(IntPtr hdc, IntPtr obj);

    [DllImport("gdi32.dll")]
    private static extern bool DeleteObject(IntPtr obj);

    [DllImport("user32.dll", SetLastError = true)]
    private static extern bool UpdateLayeredWindow(
        IntPtr hWnd,
        IntPtr destinationDc,
        ref NativePoint destination,
        ref NativeSize size,
        IntPtr sourceDc,
        ref NativePoint source,
        uint colorKey,
        ref BlendFunction blend,
        uint flags);
}
