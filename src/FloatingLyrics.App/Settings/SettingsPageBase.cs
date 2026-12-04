using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using FloatingLyrics.App.Configuration;
using FloatingLyrics.Core.Config;

namespace FloatingLyrics.App.Settings;

/// <summary>
/// Logic-only base for the five settings pages. Each page owns its header and
/// "恢复默认" button; the base confirms the reset, applies only the page's
/// scope and reports the result through the shell's notify callback.
/// </summary>
public abstract class SettingsPageBase : System.Windows.Controls.Page
{
    private readonly Action<string, bool> _notify;
    private ScrollViewer? _pageScroll;
    private Window? _hostWindow;

    protected SettingsPageBase(ConfigService config, Action<string, bool> notify)
    {
        Config = config ?? throw new ArgumentNullException(nameof(config));
        _notify = notify ?? throw new ArgumentNullException(nameof(notify));

        // Without a stretched page the hosting Frame sizes to content and the
        // ScrollViewer never gets a bounded viewport, so pages cannot scroll.
        // Page has no content-alignment properties; stretch the page itself.
        VerticalAlignment = System.Windows.VerticalAlignment.Stretch;
        HorizontalAlignment = System.Windows.HorizontalAlignment.Stretch;

        Loaded += OnPageLoaded;
        Unloaded += OnPageUnloaded;
    }

    private void OnPageLoaded(object? sender, RoutedEventArgs e)
    {
        _pageScroll ??= FindDescendant<ScrollViewer>(this);
        _hostWindow = Window.GetWindow(this);
        if (_hostWindow is not null)
        {
            _hostWindow.SizeChanged -= OnHostSizeChanged;
            _hostWindow.SizeChanged += OnHostSizeChanged;
        }

        UpdateScrollLimit();
    }

    private void OnPageUnloaded(object? sender, RoutedEventArgs e)
    {
        if (_hostWindow is not null)
        {
            _hostWindow.SizeChanged -= OnHostSizeChanged;
            _hostWindow = null;
        }
    }

    private void OnHostSizeChanged(object? sender, SizeChangedEventArgs e) => UpdateScrollLimit();

    // The NavigationView Frame does not constrain a content-sized Page, so cap
    // the page's ScrollViewer directly; 52 DIP is the TitleBar plus content
    // offset. Tune if the visual check shows clipping.
    private void UpdateScrollLimit()
    {
        if (_pageScroll is null || _hostWindow is null)
        {
            return;
        }

        _pageScroll.MaxHeight = Math.Max(0, _hostWindow.ActualHeight - 52);
    }

    private static T? FindDescendant<T>(DependencyObject root) where T : DependencyObject
    {
        for (var i = 0; i < VisualTreeHelper.GetChildrenCount(root); i++)
        {
            var child = VisualTreeHelper.GetChild(root, i);
            if (child is T match)
            {
                return match;
            }

            if (FindDescendant<T>(child) is { } descendant)
            {
                return descendant;
            }
        }

        return null;
    }

    protected ConfigService Config { get; }

    /// <summary>Chinese page name used in the reset prompt.</summary>
    protected abstract string SectionTitle { get; }

    protected void Notify(string message, bool isError = false) => _notify(message, isError);

    /// <summary>Restores only the configuration fields this page shows.</summary>
    protected abstract void ResetScope(AppConfig config);

    protected abstract void ReloadFromConfig();

    /// <summary>Cleanup the defaults cannot express, run before they are written.</summary>
    protected virtual void BeforeReset() { }

    protected async Task ResetPageAsync()
    {
        var confirm = new Wpf.Ui.Controls.MessageBox
        {
            Owner = Window.GetWindow(this),
            Title = "恢复本页默认",
            Content = $"将只恢复「{SectionTitle}」设置为默认值，确定继续吗？",
            PrimaryButtonText = "恢复",
            CloseButtonText = "取消",
        };

        if (await confirm.ShowDialogAsync() != Wpf.Ui.Controls.MessageBoxResult.Primary)
        {
            return;
        }

        BeforeReset();
        Config.Update(ResetScope);
        ReloadFromConfig();
        Notify($"已恢复「{SectionTitle}」默认设置");
    }
}
