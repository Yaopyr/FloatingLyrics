namespace FloatingLyrics.App.Settings.Controls;

/// <summary>
/// Preset swatches shared by <see cref="ColorField"/> and the custom palette
/// editor. Values stay identical to the presets the old WPF-UI colour field
/// offered.
/// </summary>
internal static class ColorPresets
{
    public static IReadOnlyList<string> Hex { get; } =
    [
        "#FFFFFF",
        "#F2F5F9",
        "#FFD166",
        "#FF8A5C",
        "#FF6B9A",
        "#E85D75",
        "#7BD88F",
        "#66D9C8",
        "#4FC3F7",
        "#7C9CFF",
        "#B58CFF",
        "#9AA4B2",
    ];
}
