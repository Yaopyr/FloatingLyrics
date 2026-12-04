using System.Windows;
using System.Windows.Automation;
using System.Windows.Input;
using KeyEventArgs = System.Windows.Input.KeyEventArgs;
using TextBox = System.Windows.Controls.TextBox;
using TextBlock = System.Windows.Controls.TextBlock;

namespace FloatingLyrics.App.Settings.Controls;

/// <summary>
/// Captures one key chord (modifiers + a single key) into a read-only TextBox
/// using the <c>Ctrl+Alt+L</c> format understood by <c>HotkeyManager</c>. An
/// empty string disables the hotkey. Escape clears the value, Backspace removes
/// the last token, and a bare key flags an error without changing the value.
/// </summary>
internal sealed class HotkeyField
{
    private readonly TextBox _box;
    private readonly TextBlock _errorText;
    private readonly HotkeyEditState _editState = new();

    public HotkeyField(TextBox box, TextBlock errorText, string accessibleName)
    {
        _box = box;
        _errorText = errorText;

        box.IsReadOnly = true;
        AutomationProperties.SetName(box, accessibleName);
        AutomationProperties.SetHelpText(box, "按下修饰键和一个按键；Backspace 删除，Escape 清空。");

        box.PreviewKeyDown += OnPreviewKeyDown;
        box.LostKeyboardFocus += OnLostKeyboardFocus;
    }

    public event EventHandler<string>? CombinationChanged;

    /// <summary>
    /// External assignment (config load, save, reset). A changed value clears
    /// the dirty flag; an unchanged value leaves it, so a forced reload must
    /// call <see cref="ClearDirty"/>.
    /// </summary>
    public string Combination
    {
        get => _box.Text;
        set
        {
            if (string.Equals(_box.Text, value, StringComparison.Ordinal))
            {
                return;
            }

            _box.Text = value;
            _editState.SetExternalValue();
        }
    }

    public bool IsDirty => _editState.IsDirty;

    public bool HasError
    {
        get => _errorText.Visibility == Visibility.Visible;
        set => _errorText.Visibility = value ? Visibility.Visible : Visibility.Collapsed;
    }

    public void ClearDirty() => _editState.SetExternalValue();

    internal bool HandleKey(Key key, ModifierKeys modifiers)
    {
        if (IsModifier(key))
        {
            // A lone modifier is not a chord; keep waiting for the main key.
            return true;
        }

        if (key == Key.Escape)
        {
            SetFromUser(string.Empty);
            HasError = false;
            return true;
        }

        if (key == Key.Back)
        {
            RemoveLastToken();
            return true;
        }

        // Bare Tab (and Shift+Tab) keeps keyboard navigation working.
        if (key == Key.Tab && (modifiers == ModifierKeys.None || modifiers == ModifierKeys.Shift))
        {
            return false;
        }

        if (key == Key.None)
        {
            return true;
        }

        if (modifiers == ModifierKeys.None)
        {
            HasError = true;
            return true;
        }

        var combination = HotkeyFormat.BuildCombination(modifiers, key);
        if (combination is null)
        {
            // Keys that cannot be stored are ignored without an error.
            return true;
        }

        HasError = false;
        SetFromUser(combination);
        return true;
    }

    private void OnPreviewKeyDown(object sender, KeyEventArgs e)
    {
        var key = e.Key == Key.System ? e.SystemKey : e.Key;
        if (HandleKey(key, Keyboard.Modifiers))
        {
            e.Handled = true;
        }
    }

    private void OnLostKeyboardFocus(object sender, KeyboardFocusChangedEventArgs e) => HasError = false;

    private void SetFromUser(string value)
    {
        if (string.Equals(_box.Text, value, StringComparison.Ordinal))
        {
            return;
        }

        _box.Text = value;
        _editState.MarkEdited();
        CombinationChanged?.Invoke(this, value);
    }

    private void RemoveLastToken()
    {
        var tokens = ParseTokens(Combination);
        if (tokens.Count > 0)
        {
            tokens.RemoveAt(tokens.Count - 1);
        }

        // A lone modifier is not a chord; clear instead of leaving a stub.
        SetFromUser(tokens.Count >= 2 ? string.Join("+", tokens) : string.Empty);
        HasError = false;
    }

    private static List<string> ParseTokens(string combination) =>
        string.IsNullOrWhiteSpace(combination)
            ? []
            : [.. combination.Split('+', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)];

    private static bool IsModifier(Key key) =>
        key is Key.LeftCtrl or Key.RightCtrl
            or Key.LeftAlt or Key.RightAlt
            or Key.LeftShift or Key.RightShift
            or Key.LWin or Key.RWin;
}
