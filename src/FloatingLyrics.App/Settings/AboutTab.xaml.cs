using System.Reflection;
using UserControl = System.Windows.Controls.UserControl;

namespace FloatingLyrics.App.Settings;

/// <summary>
/// Static about page: version, tech stack, unofficial API/account disclaimer
/// and the privacy statement.
/// </summary>
public partial class AboutTab : UserControl
{
    public AboutTab()
    {
        InitializeComponent();
        VersionText.Text = $"版本 {GetVersion()}";
    }

    private static string GetVersion()
    {
        var assembly = typeof(AboutTab).Assembly;
        var informational = assembly
            .GetCustomAttribute<AssemblyInformationalVersionAttribute>()
            ?.InformationalVersion;
        if (!string.IsNullOrWhiteSpace(informational))
        {
            return informational.Split('+')[0];
        }

        return assembly.GetName().Version?.ToString(3) ?? "1.0.0";
    }
}
