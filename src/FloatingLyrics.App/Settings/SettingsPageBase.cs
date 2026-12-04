using System.Windows;
using FloatingLyrics.App.Configuration;
using FloatingLyrics.Core.Config;

namespace FloatingLyrics.App.Settings;

/// <summary>
/// Logic-only base for the five settings pages. Each page owns its header and
/// "恢复默认" button; the base confirms the reset, applies only the page's
/// scope and reports the result through the shell's notify callback.
/// </summary>
public abstract class SettingsPageBase : System.Windows.Controls.UserControl
{
    private readonly Action<string, bool> _notify;

    protected SettingsPageBase(ConfigService config, Action<string, bool> notify)
    {
        Config = config ?? throw new ArgumentNullException(nameof(config));
        _notify = notify ?? throw new ArgumentNullException(nameof(notify));
    }

    protected ConfigService Config { get; }

    /// <summary>Chinese page name used in the reset prompt and the status bar.</summary>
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
