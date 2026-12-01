using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;
using KeyEventArgs = System.Windows.Input.KeyEventArgs;
using UserControl = System.Windows.Controls.UserControl;

namespace FloatingLyrics.App.Settings.Controls;

/// <summary>
/// Captures one key chord (modifiers + a single key) and renders it as keycap
/// chips. The produced string uses the <c>Ctrl+Alt+L</c> format understood by
/// <c>HotkeyManager</c>; an empty string disables the hotkey. Escape clears the
/// value, Backspace removes the last chip, and a bare key flags an error.
/// </summary>
public partial class HotkeyBox : UserControl
{
    public static readonly DependencyProperty CombinationProperty = DependencyProperty.Register(
        nameof(Combination),
        typeof(string),
        typeof(HotkeyBox),
        new FrameworkPropertyMetadata(
            string.Empty,
            FrameworkPropertyMetadataOptions.BindsTwoWayByDefault,
            OnCombinationChanged));

    public static readonly DependencyProperty HasErrorProperty = DependencyProperty.Register(
        nameof(HasError),
        typeof(bool),
        typeof(HotkeyBox),
        new PropertyMetadata(false, OnHasErrorChanged));

    public static readonly DependencyProperty AccessibleNameProperty = DependencyProperty.Register(
        nameof(AccessibleName),
        typeof(string),
        typeof(HotkeyBox),
        new PropertyMetadata(string.Empty, OnAccessibleNameChanged));

    private readonly HotkeyEditState _editState = new();

    public HotkeyBox()
    {
        InitializeComponent();
        RefreshDisplay();
    }

    public event EventHandler<string>? CombinationChanged;

    /// <summary>
    /// True after the user captured a new chord and before an external
    /// assignment (save/reload/reset) supersedes it.
    /// </summary>
    public bool IsDirty => _editState.IsDirty;

    /// <summary>
    /// Clears the dirty flag explicitly. A forced reload must call this even
    /// when the assigned value is unchanged, because the DP callback that
    /// normally clears the flag only runs on an actual value change.
    /// </summary>
    public void ClearDirty() => _editState.SetExternalValue();

    public string Combination
    {
        get => (string)GetValue(CombinationProperty);
        set => SetValue(CombinationProperty, value);
    }

    public bool HasError
    {
        get => (bool)GetValue(HasErrorProperty);
        set => SetValue(HasErrorProperty, value);
    }

    public string AccessibleName
    {
        get => (string)GetValue(AccessibleNameProperty);
        set => SetValue(AccessibleNameProperty, value);
    }

    private static void OnCombinationChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        var box = (HotkeyBox)d;

        // Any value pushed in from outside (config load, save, reset) is not a
        // pending user edit. SetCombination marks user edits afterwards so this
        // handler cannot clear the flag that the edit just set.
        box._editState.SetExternalValue();
        box.RefreshDisplay();
    }

    private static void OnHasErrorChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        var box = (HotkeyBox)d;
        if (box.ErrorHint is not null)
        {
            box.ErrorHint.Visibility = (bool)e.NewValue ? Visibility.Visible : Visibility.Collapsed;
        }
    }

    private static void OnAccessibleNameChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        var name = e.NewValue as string ?? string.Empty;
        AutomationProperties.SetName(d, name);
        if (d is HotkeyBox { Chips: not null } box)
        {
            AutomationProperties.SetName(box.Chips, name);
        }
    }

    private void RefreshDisplay()
    {
        if (Chips is null)
        {
            return;
        }

        var chips = ParseChips(Combination);
        Chips.ItemsSource = chips;

        var empty = chips.Count == 0;
        Placeholder.Visibility = empty ? Visibility.Visible : Visibility.Collapsed;
        if (empty)
        {
            Placeholder.Text = IsKeyboardFocusWithin ? "等待按键…" : "点击后按下组合键";
        }
    }

    private void OnMouseLeftButtonDown(object sender, MouseButtonEventArgs e)
    {
        Focus();
        e.Handled = true;
    }

    private void OnGotKeyboardFocus(object sender, KeyboardFocusChangedEventArgs e) => RefreshDisplay();

    private void OnLostKeyboardFocus(object sender, KeyboardFocusChangedEventArgs e)
    {
        SetCurrentValue(HasErrorProperty, false);
        RefreshDisplay();
    }

    private void OnPreviewKeyDown(object sender, KeyEventArgs e)
    {
        var key = e.Key == Key.System ? e.SystemKey : e.Key;

        if (IsModifier(key))
        {
            // A lone modifier is not a chord; keep waiting for the main key.
            e.Handled = true;
            return;
        }

        if (key == Key.Escape)
        {
            SetCombination(string.Empty);
            SetCurrentValue(HasErrorProperty, false);
            e.Handled = true;
            return;
        }

        if (key == Key.Back)
        {
            RemoveLastChip();
            e.Handled = true;
            return;
        }

        // Bare Tab (and Shift+Tab) keeps keyboard navigation working.
        var modifiers = Keyboard.Modifiers;
        if (key == Key.Tab && (modifiers == ModifierKeys.None || modifiers == ModifierKeys.Shift))
        {
            return;
        }

        if (key == Key.None)
        {
            e.Handled = true;
            return;
        }

        if (modifiers == ModifierKeys.None)
        {
            SetCurrentValue(HasErrorProperty, true);
            e.Handled = true;
            return;
        }

        var combination = BuildCombination(modifiers, key);
        if (combination is null)
        {
            e.Handled = true;
            return;
        }

        SetCurrentValue(HasErrorProperty, false);
        SetCombination(combination);
        e.Handled = true;
    }

    /// <summary>
    /// Formats the chord in the HotkeyManager order (Ctrl, Alt, Shift, Win,
    /// key). Returns null for keys that cannot be stored.
    /// </summary>
    internal static string? BuildCombination(ModifierKeys modifiers, Key key)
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

    private void RemoveLastChip()
    {
        var chips = ParseChips(Combination);
        if (chips.Count == 0)
        {
            SetCurrentValue(HasErrorProperty, false);
            return;
        }

        chips.RemoveAt(chips.Count - 1);
        SetCombination(IsValidChord(chips) ? string.Join("+", chips) : string.Empty);
        SetCurrentValue(HasErrorProperty, false);
    }

    private void SetCombination(string value)
    {
        if (string.Equals(Combination, value, StringComparison.Ordinal))
        {
            RefreshDisplay();
            return;
        }

        SetCurrentValue(CombinationProperty, value);
        _editState.MarkEdited();
        CombinationChanged?.Invoke(this, value);
    }

    private static List<string> ParseChips(string combination) =>
        string.IsNullOrWhiteSpace(combination)
            ? []
            : [.. combination.Split('+', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)];

    private static bool IsValidChord(IReadOnlyList<string> chips) =>
        chips.Count >= 2 && !IsModifierName(chips[^1]);

    private static bool IsModifierName(string name) =>
        name.Equals("Ctrl", StringComparison.OrdinalIgnoreCase)
        || name.Equals("Control", StringComparison.OrdinalIgnoreCase)
        || name.Equals("Alt", StringComparison.OrdinalIgnoreCase)
        || name.Equals("Shift", StringComparison.OrdinalIgnoreCase)
        || name.Equals("Win", StringComparison.OrdinalIgnoreCase)
        || name.Equals("Windows", StringComparison.OrdinalIgnoreCase);

    private static bool IsModifier(Key key) =>
        key is Key.LeftCtrl or Key.RightCtrl
            or Key.LeftAlt or Key.RightAlt
            or Key.LeftShift or Key.RightShift
            or Key.LWin or Key.RWin;

    private static string? KeyToken(Key key) => key switch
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
