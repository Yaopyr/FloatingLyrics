namespace FloatingLyrics.App.Settings.Controls;

/// <summary>
/// Decides whether a config load may overwrite an editable control: forced
/// loads always win, non-forced loads leave user edits intact.
/// </summary>
public static class HotkeyLoadPolicy
{
    public static bool ShouldApply(bool force, bool isDirty) => force || !isDirty;
}
