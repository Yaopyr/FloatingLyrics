using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using FloatingLyrics.App.Settings.Controls;

namespace FloatingLyrics.App.Tests.Settings;

public class HotkeyFieldTests
{
    private static (HotkeyField Field, TextBox Box, TextBlock Error) Create()
    {
        var box = new TextBox();
        var error = new TextBlock { Visibility = Visibility.Collapsed };
        return (new HotkeyField(box, error, "测试热键"), box, error);
    }

    [StaFact]
    public void ExternalCombination_UpdatesTextAndClearsDirty()
    {
        var (field, box, _) = Create();
        field.Combination = "Ctrl+Alt+L";
        Assert.Equal("Ctrl+Alt+L", box.Text);
        Assert.False(field.IsDirty);
    }

    [StaFact]
    public void Capture_WithModifier_SetsCombinationMarksDirtyAndRaises()
    {
        var (field, _, _) = Create();
        string? raised = null;
        field.CombinationChanged += (_, value) => raised = value;

        Assert.True(field.HandleKey(Key.L, ModifierKeys.Control | ModifierKeys.Alt));

        Assert.Equal("Ctrl+Alt+L", field.Combination);
        Assert.True(field.IsDirty);
        Assert.Equal("Ctrl+Alt+L", raised);
    }

    [StaFact]
    public void Capture_BareKey_FlagsErrorAndKeepsValue()
    {
        var (field, _, error) = Create();
        field.Combination = "Ctrl+Alt+L";

        Assert.True(field.HandleKey(Key.K, ModifierKeys.None));

        Assert.Equal("Ctrl+Alt+L", field.Combination);
        Assert.True(field.HasError);
        Assert.Equal(Visibility.Visible, error.Visibility);
    }

    [StaFact]
    public void Escape_CancelsPendingEditAndRestoresCommittedValue()
    {
        var (field, _, _) = Create();
        field.Combination = "Ctrl+Alt+L";
        field.HandleKey(Key.K, ModifierKeys.Control | ModifierKeys.Shift);

        Assert.True(field.HandleKey(Key.Escape, ModifierKeys.None));

        Assert.Equal("Ctrl+Alt+L", field.Combination);
        Assert.False(field.IsDirty);
        Assert.False(field.HasError);
    }

    [StaFact]
    public void Backspace_ClearsCombination()
    {
        var (field, _, _) = Create();
        field.Combination = "Ctrl+Alt+L";

        Assert.True(field.HandleKey(Key.Back, ModifierKeys.None));

        Assert.Equal(string.Empty, field.Combination);
    }

    [StaFact]
    public void UnmodifiedTab_IsNotHandled()
    {
        var (field, _, _) = Create();
        Assert.False(field.HandleKey(Key.Tab, ModifierKeys.None));
    }

    [StaFact]
    public void ClearDirty_ResetsTheFlag()
    {
        var (field, _, _) = Create();
        field.HandleKey(Key.L, ModifierKeys.Control);
        Assert.True(field.IsDirty);
        field.ClearDirty();
        Assert.False(field.IsDirty);
        Assert.True(field.HandleKey(Key.Escape, ModifierKeys.None));
        Assert.Equal("Ctrl+L", field.Combination);
    }
}
