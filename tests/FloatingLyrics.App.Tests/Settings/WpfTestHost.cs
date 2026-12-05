using System;
using System.Linq;
using System.Threading;
using System.Windows;
using System.Windows.Threading;
using FloatingLyrics.App.Settings.Theme;

namespace FloatingLyrics.App.Tests.Settings;

/// <summary>
/// Owns the single WPF <see cref="Application"/> for the test process on one
/// dedicated STA thread. WPF allows only one Application per AppDomain and
/// <see cref="Application.Current"/> is thread-affine, so every test that
/// touches application resources (theme tokens, HandyControl themes, windows)
/// must run its body through <see cref="Run"/> instead of creating its own
/// Application on whichever STA thread the test runner happens to rent.
/// </summary>
internal static class WpfTestHost
{
    private static readonly Lazy<Dispatcher> HostDispatcher =
        new(StartHost, LazyThreadSafetyMode.ExecutionAndPublication);

    /// <summary>Runs <paramref name="action"/> on the shared WPF STA thread.</summary>
    public static void Run(Action action)
    {
        ArgumentNullException.ThrowIfNull(action);

        var dispatcher = HostDispatcher.Value;
        if (dispatcher.CheckAccess())
        {
            EnsureTokens();
            action();
            return;
        }

        dispatcher.Invoke(() =>
        {
            EnsureTokens();
            action();
        });
    }

    private static Dispatcher StartHost()
    {
        Dispatcher? dispatcher = null;
        Exception? startupError = null;
        using var ready = new ManualResetEventSlim(false);

        var thread = new Thread(() =>
        {
            try
            {
                var application = new Application { ShutdownMode = ShutdownMode.OnExplicitShutdown };
                EnsureTokens(application);
                dispatcher = Dispatcher.CurrentDispatcher;
            }
            catch (Exception ex)
            {
                startupError = ex;
            }
            finally
            {
                ready.Set();
            }

            if (startupError is null)
            {
                Dispatcher.Run();
            }
        })
        {
            IsBackground = true,
            Name = "WpfTestHost",
        };
        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
        ready.Wait();

        if (startupError is not null)
        {
            throw new InvalidOperationException("The shared WPF test host could not start.", startupError);
        }

        return dispatcher ?? throw new InvalidOperationException("The shared WPF test host did not publish a dispatcher.");
    }

    private static void EnsureTokens()
    {
        if (System.Windows.Application.Current is { } application)
        {
            EnsureTokens(application);
        }
    }

    private static void EnsureTokens(Application application)
    {
        var dictionaries = application.Resources.MergedDictionaries;
        if (!dictionaries.Any(IsTokenDictionary))
        {
            dictionaries.Add(SystemThemeController.CreateTokenDictionary(isDark: true));
        }
    }

    private static bool IsTokenDictionary(ResourceDictionary dictionary)
    {
        var source = dictionary.Source?.OriginalString;
        return source is not null
            && (source.EndsWith("ThemeDictionary.Dark.xaml", StringComparison.OrdinalIgnoreCase)
                || source.EndsWith("ThemeDictionary.Light.xaml", StringComparison.OrdinalIgnoreCase));
    }
}
