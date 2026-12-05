namespace FloatingLyrics.App.Settings.Theme;

/// <summary>
/// Pure data description of the colour tokens from design doc section 11. The
/// XAML dictionaries next to this file expose the same keys as brushes, and
/// <see cref="SystemThemeController"/> swaps those dictionaries when the Windows
/// theme changes.
/// </summary>
/// <param name="Colors">Token name to <c>#RRGGBB</c> / <c>#AARRGGBB</c> value.</param>
internal sealed record ThemeTokens(IReadOnlyDictionary<string, string> Colors)
{
    /// <summary>Prefix of the resource keys exposed by the XAML dictionaries.</summary>
    public const string ResourceKeyPrefix = "ThemeTokens.";

    public static ThemeTokens Dark { get; } = new(new Dictionary<string, string>(StringComparer.Ordinal)
    {
        ["WindowBackground"] = "#1B1B1F",
        ["PanelBackground"] = "#242429",
        ["Stroke"] = "#33333A",
        ["TextPrimary"] = "#E8E8EC",
        ["TextSecondary"] = "#9A9AA5",
        ["TextDisabled"] = "#6A6A75",
        ["Accent"] = "#6E9BFF",
        ["OnAccent"] = "#FFFFFF",
        ["Success"] = "#3FBF7F",
        ["Warning"] = "#E0A030",
        ["Danger"] = "#E5484D",
    });

    public static ThemeTokens Light { get; } = new(new Dictionary<string, string>(StringComparer.Ordinal)
    {
        ["WindowBackground"] = "#F6F7F9",
        ["PanelBackground"] = "#FFFFFF",
        ["Stroke"] = "#E3E5EA",
        ["TextPrimary"] = "#1A1C20",
        ["TextSecondary"] = "#5F6672",
        ["TextDisabled"] = "#A0A6B0",
        ["Accent"] = "#3B6FE0",
        ["OnAccent"] = "#FFFFFF",
        ["Success"] = "#1F9D55",
        ["Warning"] = "#B7791F",
        ["Danger"] = "#D93A3A",
    });

    /// <summary>Resource key of a token brush, e.g. <c>ThemeTokens.Accent</c>.</summary>
    public static string ResourceKey(string token) => ResourceKeyPrefix + token;
}
