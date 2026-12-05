namespace FloatingLyrics.App.Settings.Stage;

/// <summary>
/// The three synthetic lines the settings stage loops through. The second line
/// carries a translation so the translation subline can be previewed when the
/// user turns it on.
/// </summary>
internal static class StagePreviewLines
{
    internal static IReadOnlyList<(string Text, string? Translation)> Samples { get; } =
    [
        ("夜空中最亮的星", null),
        ("请指引我靠近你", "Please guide me closer to you"),
        ("透明歌词正在逐字弹出", null),
    ];
}
