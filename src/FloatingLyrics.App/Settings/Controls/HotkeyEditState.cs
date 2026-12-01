namespace FloatingLyrics.App.Settings.Controls;

/// <summary>
/// Dirty flag for an editable value. External assignments (config reloads)
/// clear the flag; only a real user edit marks it.
/// </summary>
public sealed class HotkeyEditState
{
    public bool IsDirty { get; private set; }

    public void MarkEdited() => IsDirty = true;

    public void SetExternalValue() => IsDirty = false;
}
