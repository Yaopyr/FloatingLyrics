using System.Windows;
using FloatingLyrics.App.Preview;

namespace FloatingLyrics.App;

/// <summary>
/// Interaction logic for App.xaml
/// </summary>
public partial class App : System.Windows.Application
{
    protected override void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);

        if (e.Args.Any(argument => string.Equals(argument, "--preview", StringComparison.OrdinalIgnoreCase)))
        {
            ShutdownMode = ShutdownMode.OnExplicitShutdown;
            new PreviewRunner().Start();
            return;
        }

        Shutdown();
    }
}
