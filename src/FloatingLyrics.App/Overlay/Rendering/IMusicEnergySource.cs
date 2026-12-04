namespace FloatingLyrics.App.Overlay.Rendering;

/// <summary>
/// One sampled music energy reading: normalized level and punch plus whether the
/// underlying audio capture is currently available.
/// </summary>
public readonly record struct MusicEnergySnapshot(double Level, double Punch, bool IsAudioAvailable)
{
    public static MusicEnergySnapshot Unavailable { get; } = new(0, 0, false);
}

/// <summary>
/// Read-only source of the latest music energy snapshot for the overlay.
/// </summary>
public interface IMusicEnergySource
{
    MusicEnergySnapshot Read();
}

/// <summary>
/// Resolved music-reactive rendering options: whether the effect is on, how strong
/// it may get, whether to synthesize preview energy, and the line scale ceiling.
/// </summary>
public readonly record struct MusicReactiveOptions(
    bool Enabled,
    double Intensity,
    bool SyntheticPreview,
    double MaxLineScale)
{
    public static MusicReactiveOptions Disabled { get; } = new(false, 0, false, 1);
}
