using System;
using System.Windows;
using UserControl = System.Windows.Controls.UserControl;

namespace FloatingLyrics.App.Settings.Panels;

/// <summary>
/// Placeholder for the system inspector. Task 12 replaces the body with the
/// real controls; the section title and the scope reset button are already
/// wired so the shell can drive the scope reset.
/// </summary>
public sealed partial class SystemPanel : UserControl
{
    public SystemPanel() => InitializeComponent();

    /// <summary>Title shown above the panel body.</summary>
    internal string SectionTitle => TitleText.Text;

    /// <summary>Raised when the user asks to restore this scope's defaults.</summary>
    internal event EventHandler? ResetRequested;

    private void OnResetClick(object sender, RoutedEventArgs e) =>
        ResetRequested?.Invoke(this, EventArgs.Empty);
}
