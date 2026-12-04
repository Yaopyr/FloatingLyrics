using System.Windows.Input;

namespace FloatingLyrics.App.Settings.Controls;

/// <summary>
/// Formats a key chord into the <c>Ctrl+Alt+L</c> string understood by
/// <c>HotkeyManager</c>.
/// </summary>
internal static class HotkeyFormat
{
    /// <summary>
    /// Formats the chord in the HotkeyManager order (Ctrl, Alt, Shift, Win,
    /// key). Returns null for keys that cannot be stored.
    /// </summary>
    public static string? BuildCombination(ModifierKeys modifiers, Key key)
    {
        var token = KeyToken(key);
        if (token is null)
        {
            return null;
        }

        var parts = new List<string>(5);
        if (modifiers.HasFlag(ModifierKeys.Control))
        {
            parts.Add("Ctrl");
        }

        if (modifiers.HasFlag(ModifierKeys.Alt))
        {
            parts.Add("Alt");
        }

        if (modifiers.HasFlag(ModifierKeys.Shift))
        {
            parts.Add("Shift");
        }

        if (modifiers.HasFlag(ModifierKeys.Windows))
        {
            parts.Add("Win");
        }

        parts.Add(token);
        return string.Join("+", parts);
    }

    public static string? KeyToken(Key key) => key switch
    {
        Key.None or Key.ImeProcessed or Key.DeadCharProcessed => null,
        Key.D0 => "0",
        Key.D1 => "1",
        Key.D2 => "2",
        Key.D3 => "3",
        Key.D4 => "4",
        Key.D5 => "5",
        Key.D6 => "6",
        Key.D7 => "7",
        Key.D8 => "8",
        Key.D9 => "9",
        _ => key.ToString(),
    };
}
