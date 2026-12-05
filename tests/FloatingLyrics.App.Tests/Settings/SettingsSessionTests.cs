using System.IO;
using System.Windows.Threading;
using FloatingLyrics.App.Configuration;
using FloatingLyrics.App.Settings;
using FloatingLyrics.Core.Config;

namespace FloatingLyrics.App.Tests.Settings;

/// <summary>
/// The bridge between the settings UI and <see cref="ConfigService"/>: reads,
/// writes, save status, lightweight notifications and scope resets. The
/// dispatcher-bound parts need a real STA thread, hence <see cref="StaFactAttribute"/>.
/// </summary>
public class SettingsSessionTests
{
    [StaFact]
    public void Update_MovesSaveStatusFromSavingToSaved()
    {
        using var workspace = new TempWorkspace();
        using var configService = new ConfigService(new ConfigStore(workspace.ConfigPath));
        using var session = new SettingsSession(configService);

        var statuses = new List<SaveStatus>();
        session.SaveStatusChanged += statuses.Add;

        Assert.Equal(SaveStatus.Idle, session.SaveStatus);

        var mutateCalls = 0;
        session.Update(config =>
        {
            mutateCalls++;
            config.Appearance.FontSize = 40;
        });

        Assert.Equal(1, mutateCalls);
        Assert.Equal(SaveStatus.Saving, session.SaveStatus);
        Assert.Equal(40, session.Current.Appearance.FontSize);

        PumpUntil(() => session.SaveStatus == SaveStatus.Saved);

        Assert.Equal(SaveStatus.Saved, session.SaveStatus);
        Assert.Equal(new[] { SaveStatus.Saving, SaveStatus.Saved }, statuses);
    }

    /// <summary>
    /// Review focus 2: an external edit of config.json refreshes the UI but must
    /// never be written back, otherwise the file bounces between two writers.
    /// </summary>
    [StaFact]
    public void ExternalChange_RefreshesStateWithoutWritingBack()
    {
        using var workspace = new TempWorkspace();
        using var configService = new ConfigService(new ConfigStore(workspace.ConfigPath));
        using var session = new SettingsSession(configService);

        var mutateCalls = 0;
        var statuses = new List<SaveStatus>();
        var changed = new List<AppConfig>();
        session.SaveStatusChanged += statuses.Add;
        session.Changed += changed.Add;

        // The user edits config.json by hand while the settings window is open.
        var external = AppConfig.CreateDefault();
        external.Appearance.FontSize = 44;
        new ConfigStore(workspace.ConfigPath).Save(external);
        var writtenAt = File.GetLastWriteTimeUtc(workspace.ConfigPath);
        configService.ReloadFromDisk();

        Assert.Equal(44, session.Current.Appearance.FontSize);
        Assert.Same(configService.Current, session.Current);
        Assert.Equal(0, mutateCalls);
        Assert.Equal(SaveStatus.Idle, session.SaveStatus);
        Assert.Empty(statuses);

        // A write-back would flip the session into Saving and rewrite the file, and
        // it would surface as a second Changed event. ConfigService raises Changed
        // on its own dispatcher, which another test class in this assembly can leave
        // unpumped (a process-wide Application created on a different STA thread),
        // so zero forwarded events is valid; more than one never is.
        Pump(TimeSpan.FromMilliseconds(700));
        Assert.Equal(SaveStatus.Idle, session.SaveStatus);
        Assert.Empty(statuses);
        Assert.True(changed.Count <= 1, $"the external change was forwarded {changed.Count} times.");
        Assert.All(changed, config => Assert.Equal(44, config.Appearance.FontSize));
        Assert.Equal(writtenAt, File.GetLastWriteTimeUtc(workspace.ConfigPath));
    }

    [StaFact]
    public void ResetScope_OnlyRestoresTheFieldsOfThatScope()
    {
        using var workspace = new TempWorkspace();
        using var configService = new ConfigService(new ConfigStore(workspace.ConfigPath));
        using var session = new SettingsSession(configService);

        session.Update(config =>
        {
            config.Appearance.FontSize = 40;
            config.Animation.ColorGlow = false;
            config.Animation.SpeedMultiplier = 1.5;
            config.Layout.MaxVisibleLines = 4;
            config.Lyrics.SyncOffsetSeconds = 2.5;
            config.System.AutoStart = true;
        });

        session.ResetScope(SettingsScope.System);

        Assert.False(session.Current.System.AutoStart);
        Assert.Equal(40, session.Current.Appearance.FontSize);
        Assert.False(session.Current.Animation.ColorGlow);
        Assert.Equal(1.5, session.Current.Animation.SpeedMultiplier);
        Assert.Equal(4, session.Current.Layout.MaxVisibleLines);
        Assert.Equal(2.5, session.Current.Lyrics.SyncOffsetSeconds);
    }

    [StaFact]
    public void Notify_RaisesNotifiedWithMessageAndErrorFlag()
    {
        using var workspace = new TempWorkspace();
        using var configService = new ConfigService(new ConfigStore(workspace.ConfigPath));
        using var session = new SettingsSession(configService);

        var notifications = new List<(string Message, bool IsError)>();
        session.Notified += (message, isError) => notifications.Add((message, isError));

        session.Notify("已保存热键");
        session.Notify("热键注册失败", isError: true);

        Assert.Equal(new[] { ("已保存热键", false), ("热键注册失败", true) }, notifications);
    }

    [StaFact]
    public void SaveFailure_MovesSaveStatusToFailedAndKeepsIt()
    {
        using var workspace = new TempWorkspace();
        using var configService = new ConfigService(new ConfigStore(CreateBlockedConfigPath(workspace.Root)));
        using var session = new SettingsSession(configService);

        var statuses = new List<SaveStatus>();
        session.SaveStatusChanged += statuses.Add;

        session.Update(config => config.Appearance.FontSize = 40);
        Assert.Equal(SaveStatus.Saving, session.SaveStatus);

        // Flush the debounced write explicitly: the failure has to be reported
        // without depending on ConfigService's own debounce timer.
        configService.SaveNow();

        Assert.Equal(SaveStatus.Failed, session.SaveStatus);

        // Failed sticks until the next successful save; a late status tick must not clear it.
        Pump(TimeSpan.FromMilliseconds(700));

        Assert.Equal(SaveStatus.Failed, session.SaveStatus);
        var failedAt = statuses.IndexOf(SaveStatus.Failed);
        Assert.True(failedAt >= 0, $"SaveStatusChanged never reported Failed: {string.Join(", ", statuses)}.");
        Assert.DoesNotContain(SaveStatus.Saved, statuses.Skip(failedAt));
    }

    [StaFact]
    public void Dispose_StopsListeningToTheConfigurationService()
    {
        using var workspace = new TempWorkspace();
        using var configService = new ConfigService(new ConfigStore(workspace.ConfigPath));
        var session = new SettingsSession(configService);

        var changed = 0;
        var statuses = 0;
        var notified = 0;
        session.Changed += _ => changed++;
        session.SaveStatusChanged += _ => statuses++;
        session.Notified += (_, _) => notified++;

        session.Dispose();
        session.Dispose();

        var external = AppConfig.CreateDefault();
        external.Appearance.FontSize = 44;
        new ConfigStore(workspace.ConfigPath).Save(external);
        configService.ReloadFromDisk();

        // Late UI callbacks must not resurrect a disposed session.
        session.Update(config => config.Appearance.FontSize = 30);
        session.ResetScope(SettingsScope.Appearance);
        session.Notify("已保存热键");

        Assert.Equal(0, changed);
        Assert.Equal(0, statuses);
        Assert.Equal(0, notified);
        Assert.Equal(44, configService.Current.Appearance.FontSize);
    }

    private static string CreateBlockedConfigPath(string root)
    {
        // A file where the config directory should be makes every save fail with
        // an IOException, which is what ConfigService reports through SaveFailed.
        var blocker = Path.Combine(root, "blocked");
        File.WriteAllText(blocker, "not a directory");
        return Path.Combine(blocker, "config.json");
    }

    private static void PumpUntil(Func<bool> condition, int timeoutMilliseconds = 5000)
    {
        var deadline = Environment.TickCount64 + timeoutMilliseconds;
        while (!condition() && Environment.TickCount64 < deadline)
        {
            PumpOnce();
            Thread.Sleep(10);
        }
    }

    private static void Pump(TimeSpan duration)
    {
        var deadline = Environment.TickCount64 + (long)duration.TotalMilliseconds;
        while (Environment.TickCount64 < deadline)
        {
            PumpOnce();
            Thread.Sleep(10);
        }
    }

    private static void PumpOnce()
    {
        var frame = new DispatcherFrame();
        Dispatcher.CurrentDispatcher.BeginInvoke(
            DispatcherPriority.Background,
            new Action(() => frame.Continue = false));
        Dispatcher.PushFrame(frame);
    }

    private sealed class TempWorkspace : IDisposable
    {
        public TempWorkspace()
        {
            Root = Path.Combine(Path.GetTempPath(), "FloatingLyrics.SettingsSessionTests", Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(Root);
            ConfigPath = Path.Combine(Root, "config.json");
        }

        public string Root { get; }

        public string ConfigPath { get; }

        public void Dispose()
        {
            try
            {
                Directory.Delete(Root, recursive: true);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                // A locked temp file must not fail the test.
            }
        }
    }
}
