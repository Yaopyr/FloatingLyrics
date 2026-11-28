using System.Runtime.InteropServices;
using System.Windows.Input;
using System.Windows.Interop;

namespace FloatingLyrics.App.Infrastructure;

/// <summary>
/// Registers global hotkeys on a hidden <see cref="HwndSource"/> and raises
/// events when they fire. Parsed combinations use the "Ctrl+Alt+L" form.
/// </summary>
public sealed class HotkeyManager : IDisposable
{
    private const int WmHotkey = 0x0312;
    private const uint ModAlt = 0x0001;
    private const uint ModControl = 0x0002;
    private const uint ModShift = 0x0004;
    private const uint ModWin = 0x0008;
    private const uint ModNoRepeat = 0x4000;
    private const int ToggleId = 0x4C01;
    private const int PauseId = 0x4C02;
    private const int SettingsId = 0x4C03;

    private readonly HwndSource _source;
    private readonly IntPtr _hwnd;
    private readonly List<int> _registered = [];
    private bool _disposed;

    public HotkeyManager()
    {
        var parameters = new HwndSourceParameters("FloatingLyricsHotkeys")
        {
            WindowStyle = 0,
            ExtendedWindowStyle = 0,
            Width = 0,
            Height = 0,
            PositionX = -10000,
            PositionY = -10000,
        };

        _source = new HwndSource(parameters);
        _hwnd = _source.Handle;
        _source.AddHook(WndProc);
    }

    public event Action? ToggleRequested;

    public event Action? PauseRequested;

    public event Action? SettingsRequested;

    /// <summary>
    /// Unregisters any previous combination and registers all three hotkeys.
    /// On failure the already registered combination is rolled back and
    /// <paramref name="error"/> explains which hotkey failed.
    /// </summary>
    public bool TryRegister(string toggle, string pause, string settings, out string? error)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);

        var specs = new (int Id, string Spec, string Label)[]
        {
            (ToggleId, toggle, "显示/隐藏歌词"),
            (PauseId, pause, "暂停/恢复歌词"),
            (SettingsId, settings, "打开设置"),
        };

        var parsed = new List<(int Id, uint Modifiers, uint VirtualKey, string Spec, string Label)>(specs.Length);
        foreach (var (id, spec, label) in specs)
        {
            if (!TryParse(spec, out var modifiers, out var virtualKey, out var reason))
            {
                error = $"{label}热键“{spec}”无效：{reason}";
                return false;
            }

            if (parsed.Any(existing => existing.Modifiers == modifiers && existing.VirtualKey == virtualKey))
            {
                error = $"{label}热键“{spec}”与其他热键重复。";
                return false;
            }

            parsed.Add((id, modifiers, virtualKey, spec, label));
        }

        // Only drop the working combination once the new one is fully valid.
        UnregisterAll();

        foreach (var (id, modifiers, virtualKey, spec, label) in parsed)
        {
            if (!NativeMethods.RegisterHotKey(_hwnd, id, modifiers | ModNoRepeat, virtualKey))
            {
                var code = Marshal.GetLastWin32Error();
                UnregisterAll();
                error = $"{label}热键“{spec}”注册失败（错误码 {code}），可能已被其他程序占用。";
                return false;
            }

            _registered.Add(id);
        }

        error = null;
        return true;
    }

    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        UnregisterAll();
        _source.RemoveHook(WndProc);
        _source.Dispose();
    }

    private void UnregisterAll()
    {
        foreach (var id in _registered)
        {
            NativeMethods.UnregisterHotKey(_hwnd, id);
        }

        _registered.Clear();
    }

    private IntPtr WndProc(IntPtr hwnd, int msg, IntPtr wParam, IntPtr lParam, ref bool handled)
    {
        if (msg != WmHotkey)
        {
            return IntPtr.Zero;
        }

        var id = wParam.ToInt32();
        Action? handler = id switch
        {
            ToggleId => ToggleRequested,
            PauseId => PauseRequested,
            SettingsId => SettingsRequested,
            _ => null,
        };

        if (handler is not null)
        {
            handled = true;
            AppLog.Info($"Global hotkey pressed: {Describe(id)}.");
            try
            {
                handler();
            }
            catch (Exception ex)
            {
                AppLog.Error($"Global hotkey {Describe(id)} handler failed.", ex);
            }
        }

        return IntPtr.Zero;
    }

    private static bool TryParse(
        string spec,
        out uint modifiers,
        out uint virtualKey,
        out string? reason)
    {
        modifiers = 0;
        virtualKey = 0;
        reason = null;

        if (string.IsNullOrWhiteSpace(spec))
        {
            reason = "热键为空";
            return false;
        }

        var tokens = spec.Split(
            '+',
            StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        if (tokens.Length < 2)
        {
            reason = "至少需要一个修饰键和一个按键";
            return false;
        }

        for (var index = 0; index < tokens.Length - 1; index++)
        {
            switch (tokens[index].ToUpperInvariant())
            {
                case "CTRL":
                case "CONTROL":
                    modifiers |= ModControl;
                    break;
                case "ALT":
                    modifiers |= ModAlt;
                    break;
                case "SHIFT":
                    modifiers |= ModShift;
                    break;
                case "WIN":
                case "WINDOWS":
                    modifiers |= ModWin;
                    break;
                default:
                    reason = $"无法识别的修饰键“{tokens[index]}”";
                    return false;
            }
        }

        if (modifiers == 0)
        {
            reason = "至少需要一个修饰键";
            return false;
        }

        if (!TryParseKey(tokens[^1], out virtualKey))
        {
            reason = $"无法识别的按键“{tokens[^1]}”";
            return false;
        }

        return true;
    }

    private static bool TryParseKey(string token, out uint virtualKey)
    {
        virtualKey = 0;

        if (token.Length == 1 && char.IsAsciiDigit(token[0]))
        {
            virtualKey = (uint)('0' + (token[0] - '0'));
            return true;
        }

        if (Enum.TryParse<Key>(token, ignoreCase: true, out var key))
        {
            virtualKey = (uint)KeyInterop.VirtualKeyFromKey(key);
            return virtualKey != 0;
        }

        return false;
    }

    private static string Describe(int id) => id switch
    {
        ToggleId => "toggle lyrics",
        PauseId => "pause lyrics",
        SettingsId => "open settings",
        _ => $"unknown ({id})",
    };

    private static class NativeMethods
    {
        [DllImport("user32.dll", SetLastError = true)]
        [return: MarshalAs(UnmanagedType.Bool)]
        internal static extern bool RegisterHotKey(IntPtr hWnd, int id, uint fsModifiers, uint vk);

        [DllImport("user32.dll", SetLastError = true)]
        [return: MarshalAs(UnmanagedType.Bool)]
        internal static extern bool UnregisterHotKey(IntPtr hWnd, int id);
    }
}
