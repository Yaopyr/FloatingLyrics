using System.ComponentModel;
using System.IO;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace FloatingLyrics.RenderProbe;

internal interface IProbeSurface
{
    bool IsReady { get; }

    string Description { get; }

    void Start();

    void Render(double timeSeconds);

    void SavePng(string path);

    void Close();
}

/// <summary>
/// Current production-shaped surface: a WPF transparent layered window whose
/// content is one Image bound to a WriteableBitmap.
/// </summary>
internal sealed class WpfProbeSurface : IProbeSurface
{
    private const double WidthDip = 1200;
    private const double HeightDip = 300;

    private readonly IReadOnlyList<BakedGlyph> _glyphs;
    private readonly Window _window;
    private readonly Image _image;
    private ProbeCompositor? _compositor;
    private WriteableBitmap? _bitmap;
    private byte[]? _frame;

    public WpfProbeSurface(IReadOnlyList<BakedGlyph> glyphs, double left, double top)
    {
        _glyphs = glyphs;
        _image = new Image
        {
            Stretch = Stretch.Fill,
            IsHitTestVisible = false,
        };
        _window = new Window
        {
            Width = WidthDip,
            Height = HeightDip,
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

    public bool IsReady => _compositor is not null;

    public string Description => _compositor is null
        ? "wpf: not ready"
        : $"wpf window {_compositor.PixelWidth}x{_compositor.PixelHeight} px"
            + $" @{_compositor.DpiScaleX * 100:F0}% dpi (WriteableBitmap)";

    public void Start() => _window.Show();

    public unsafe void Render(double timeSeconds)
    {
        if (_compositor is null || _bitmap is null || _frame is null)
        {
            return;
        }

        fixed (byte* target = _frame)
        {
            _compositor.Render(timeSeconds, target);
        }

        _bitmap.WritePixels(
            new Int32Rect(0, 0, _compositor.PixelWidth, _compositor.PixelHeight),
            _frame,
            _compositor.Stride,
            0);
    }

    public void SavePng(string path)
    {
        if (_compositor is null || _frame is null)
        {
            return;
        }

        ProbePng.Save(
            path,
            _frame,
            _compositor.PixelWidth,
            _compositor.PixelHeight,
            _compositor.Stride,
            _compositor.DpiScaleX);
    }

    public void Close()
    {
        _window.Content = null;
        _window.Close();
        _compositor = null;
        _bitmap = null;
        _frame = null;
    }

    private void Initialize()
    {
        var dpi = VisualTreeHelper.GetDpi(_image);
        _compositor = new ProbeCompositor(
            _glyphs,
            WidthDip,
            HeightDip,
            dpi.DpiScaleX,
            dpi.DpiScaleY);
        _bitmap = new WriteableBitmap(
            _compositor.PixelWidth,
            _compositor.PixelHeight,
            96,
            96,
            PixelFormats.Pbgra32,
            null);
        _frame = new byte[_compositor.Stride * _compositor.PixelHeight];
        _image.Source = _bitmap;
    }
}

/// <summary>
/// Candidate surface for 1.4: a real Win32 layered window presented with
/// UpdateLayeredWindow from a top-down 32bpp DIB section. No WPF Window, no
/// WPF render target and no redirection bitmap.
/// </summary>
internal sealed unsafe class Win32ProbeSurface : IProbeSurface
{
    private const double WidthDip = 1200;
    private const double HeightDip = 300;

    private const int WsPopup = unchecked((int)0x80000000);
    private const int WsExLayered = 0x00080000;
    private const int WsExTransparent = 0x00000020;
    private const int WsExToolWindow = 0x00000080;
    private const int WsExTopmost = 0x00000008;
    private const int WsExNoActivate = 0x08000000;
    private const int WsExNoRedirectionBitmap = 0x00200000;
    private const int SwShowNoActivate = 4;
    private const uint UlwAlpha = 0x00000002;
    private const byte AcSrcOver = 0x00;
    private const byte AcSrcAlpha = 0x01;
    private const uint BiRgb = 0;
    private const uint DibRgbColors = 0;
    private const int ErrorClassAlreadyExists = 1410;

    // Near-invisible presentation, matching the WPF probe's Opacity=0.01.
    private const byte SourceConstantAlpha = 3;

    private const string ClassName = "FloatingLyrics.RenderProbe.Layered";

    private static readonly WndProcDelegate WndProc = DefWindowProcW;
    private static bool _classRegistered;

    private readonly IReadOnlyList<BakedGlyph> _glyphs;
    private readonly double _leftDip;
    private readonly double _topDip;
    private ProbeCompositor? _compositor;
    private IntPtr _hwnd;
    private IntPtr _screenDc;
    private IntPtr _memDc;
    private IntPtr _dib;
    private IntPtr _oldBitmap;
    private IntPtr _bits;
    private int _pixelWidth;
    private int _pixelHeight;
    private int _x;
    private int _y;
    private double _dpiScale = 1.0;

    public Win32ProbeSurface(IReadOnlyList<BakedGlyph> glyphs, double left, double top)
    {
        _glyphs = glyphs;
        _leftDip = left;
        _topDip = top;
    }

    public bool IsReady => _compositor is not null;

    public string Description => _compositor is null
        ? "win32: not ready"
        : $"win32 layered {_pixelWidth}x{_pixelHeight} px @{_dpiScale * 100:F0}% dpi (DIB + UpdateLayeredWindow)";

    public void Start() => Create();

    public void Render(double timeSeconds)
    {
        if (_compositor is null || _bits == IntPtr.Zero)
        {
            return;
        }

        _compositor.Render(timeSeconds, (byte*)_bits);
        Present();
    }

    public void SavePng(string path)
    {
        if (_compositor is null || _bits == IntPtr.Zero)
        {
            return;
        }

        var frame = new byte[_compositor.Stride * _compositor.PixelHeight];
        Marshal.Copy(_bits, frame, 0, frame.Length);
        ProbePng.Save(
            path,
            frame,
            _compositor.PixelWidth,
            _compositor.PixelHeight,
            _compositor.Stride,
            _compositor.DpiScaleX);
    }

    public void Close()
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

        if (_memDc != IntPtr.Zero)
        {
            DeleteDC(_memDc);
            _memDc = IntPtr.Zero;
        }

        if (_screenDc != IntPtr.Zero)
        {
            ReleaseDC(IntPtr.Zero, _screenDc);
            _screenDc = IntPtr.Zero;
        }

        if (_hwnd != IntPtr.Zero)
        {
            DestroyWindow(_hwnd);
            _hwnd = IntPtr.Zero;
        }

        _bits = IntPtr.Zero;
        _compositor = null;
    }

    private void Create()
    {
        EnsureClassRegistered();
        var instance = GetModuleHandleW(null);
        _hwnd = CreateWindowExW(
            WsExLayered | WsExTransparent | WsExToolWindow | WsExTopmost
                | WsExNoActivate | WsExNoRedirectionBitmap,
            ClassName,
            "FloatingLyrics.RenderProbe",
            WsPopup,
            0,
            0,
            1,
            1,
            IntPtr.Zero,
            IntPtr.Zero,
            instance,
            IntPtr.Zero);
        if (_hwnd == IntPtr.Zero)
        {
            throw new Win32Exception(Marshal.GetLastWin32Error(), "CreateWindowEx failed");
        }

        var dpi = GetDpiForWindow(_hwnd);
        if (dpi == 0)
        {
            dpi = GetDpiForSystem();
        }

        if (dpi == 0)
        {
            dpi = 96;
        }

        _dpiScale = dpi / 96.0;
        _pixelWidth = Math.Max(1, (int)Math.Round(WidthDip * _dpiScale));
        _pixelHeight = Math.Max(1, (int)Math.Round(HeightDip * _dpiScale));
        _x = (int)Math.Round(_leftDip * _dpiScale);
        _y = (int)Math.Round(_topDip * _dpiScale);

        _screenDc = GetDC(IntPtr.Zero);
        _memDc = CreateCompatibleDC(_screenDc);
        var info = new BitmapInfo
        {
            Header = new BitmapInfoHeader
            {
                Size = (uint)Marshal.SizeOf<BitmapInfoHeader>(),
                Width = _pixelWidth,

                // Negative height means a top-down DIB, matching the compositor.
                Height = -_pixelHeight,
                Planes = 1,
                BitCount = 32,
                Compression = BiRgb,
            },
        };
        _dib = CreateDIBSection(
            _memDc,
            ref info,
            DibRgbColors,
            out _bits,
            IntPtr.Zero,
            0);
        if (_dib == IntPtr.Zero || _bits == IntPtr.Zero)
        {
            throw new Win32Exception(Marshal.GetLastWin32Error(), "CreateDIBSection failed");
        }

        _oldBitmap = SelectObject(_memDc, _dib);
        _compositor = new ProbeCompositor(
            _glyphs,
            WidthDip,
            HeightDip,
            _dpiScale,
            _dpiScale);
        _compositor.Render(0, (byte*)_bits);
        Present();
        ShowWindow(_hwnd, SwShowNoActivate);
    }

    private void Present()
    {
        var destination = new NativePoint { X = _x, Y = _y };
        var size = new NativeSize { Cx = _pixelWidth, Cy = _pixelHeight };
        var source = new NativePoint { X = 0, Y = 0 };
        var blend = new BlendFunction
        {
            BlendOp = AcSrcOver,
            BlendFlags = 0,
            SourceConstantAlpha = SourceConstantAlpha,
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

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode)]
    private static extern IntPtr GetModuleHandleW(string? moduleName);

    [DllImport("user32.dll")]
    private static extern uint GetDpiForWindow(IntPtr hWnd);

    [DllImport("user32.dll")]
    private static extern uint GetDpiForSystem();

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

internal static class ProbePng
{
    public static void Save(
        string path,
        byte[] pixels,
        int width,
        int height,
        int stride,
        double dpiScale)
    {
        var directory = Path.GetDirectoryName(path);
        if (!string.IsNullOrEmpty(directory))
        {
            Directory.CreateDirectory(directory);
        }

        var source = BitmapSource.Create(
            width,
            height,
            96 * dpiScale,
            96 * dpiScale,
            PixelFormats.Pbgra32,
            null,
            pixels,
            stride);
        var encoder = new PngBitmapEncoder();
        encoder.Frames.Add(BitmapFrame.Create(source));
        using var stream = File.Create(path);
        encoder.Save(stream);
    }
}
