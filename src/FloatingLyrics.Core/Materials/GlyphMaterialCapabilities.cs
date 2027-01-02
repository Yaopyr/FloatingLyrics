namespace FloatingLyrics.Core.Materials;

/// <summary>
/// Runtime capabilities that decide whether real host-backdrop glass can run
/// (ADR-0014). Pure data: the Windows app detects the flags, Core only
/// evaluates them. Every flag defaults to false, so a default instance is the
/// safe "glass unavailable" capability set and resolves material modes to
/// <see cref="GlyphRenderMode.MaterialFallback"/>.
/// </summary>
public sealed record GlyphMaterialCapabilities
{
    /// <summary>Nothing is available; real glass is impossible.</summary>
    public static GlyphMaterialCapabilities Unavailable { get; } = new();

    /// <summary>Every gate for real glass is open.</summary>
    public static GlyphMaterialCapabilities GlassReady { get; } = new()
    {
        GlassCompositorAvailable = true,
        TransparencyEffectsEnabled = true,
        Win2DActivationReady = true,
        SelfExtractReady = true,
        CanvasDeviceReady = true,
    };

    /// <summary>
    /// The Windows 11 22000+ host-backdrop compositor path (desktop window
    /// target plus GPU compositor) can be created.
    /// </summary>
    public bool GlassCompositorAvailable { get; init; }

    /// <summary>System transparency effects are enabled.</summary>
    public bool TransparencyEffectsEnabled { get; init; }

    /// <summary>Battery saver is on; Windows disables acrylic under power saver.</summary>
    public bool PowerSaverEnabled { get; init; }

    /// <summary>High contrast mode is on; system materials are suppressed.</summary>
    public bool HighContrastEnabled { get; init; }

    /// <summary>
    /// The app runs in a remote/RDP session; the desktop compositor cannot
    /// present host-backdrop glass there (ADR-0014 remote-session gate).
    /// </summary>
    public bool RemoteSession { get; init; }

    /// <summary>The Win2D assemblies activate for the single-file app.</summary>
    public bool Win2DActivationReady { get; init; }

    /// <summary>The single-file self-extract directory is writable.</summary>
    public bool SelfExtractReady { get; init; }

    /// <summary>A CanvasDevice/Compositor could be created.</summary>
    public bool CanvasDeviceReady { get; init; }

    /// <summary>True when every policy gate for real glass is open.</summary>
    public bool CanUseRealGlass =>
        GlassCompositorAvailable
        && TransparencyEffectsEnabled
        && !PowerSaverEnabled
        && !HighContrastEnabled
        && !RemoteSession
        && Win2DActivationReady
        && SelfExtractReady
        && CanvasDeviceReady;
}
