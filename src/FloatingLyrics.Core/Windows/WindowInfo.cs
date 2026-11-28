using FloatingLyrics.Core.Placement;

namespace FloatingLyrics.Core.Windows;

public readonly record struct WindowInfo(
    PixelRect Bounds,
    bool IsZoomed,
    bool IsShellWindow,
    bool IsCloaked,
    bool IsOwnWindow);
