using System.IO;
using System.Windows.Threading;
using FloatingLyrics.App.Configuration;
using FloatingLyrics.App.Engine;
using FloatingLyrics.App.Infrastructure;
using FloatingLyrics.App.Overlay;
using FloatingLyrics.App.Playback;
using FloatingLyrics.Core.Config;
using FloatingLyrics.Core.Lyrics;
using FloatingLyrics.Core.Lyrics.Arbitration;
using FloatingLyrics.App.Tests.Settings;

namespace FloatingLyrics.App.Tests.Infrastructure;

/// <summary>
/// Tests the shared tray/taskbar menu model produced by <see cref="AppMenu"/>.
/// The tray icon and the taskbar widget both render this same list, so the
/// lyric offset nudge commands must be gone here rather than in each consumer.
/// </summary>
public sealed class AppMenuTests
{
    [StaFact]
    public void Build_ContainsNoOffsetItems_AndKeepsExpectedStructure() => WpfTestHost.Run(() =>
    {
        using var fixture = new MenuFixture();
        fixture.Config.Update(c => c.System.ShowTaskbarWidget = false);

        var items = fixture.Menu.Build();

        var expected = new (bool Separator, string Text, bool Checked)[]
        {
            (false, "显示/隐藏歌词", false),
            (false, "暂停/恢复歌词", false),
            (false, "任务栏小组件", false),
            (true, string.Empty, false),
            (false, "打开设置", false),
            (false, "检查更新", false),
            (true, string.Empty, false),
            (false, "退出", false),
        };

        Assert.Equal(expected.Length, items.Count);
        for (var i = 0; i < expected.Length; i++)
        {
            Assert.Equal(expected[i].Separator, items[i].IsSeparator);
            Assert.Equal(expected[i].Text, items[i].Text);
            Assert.Equal(expected[i].Checked, items[i].IsChecked);
        }

        Assert.All(items, item => Assert.DoesNotContain("偏移", item.Text));
    });

    [StaFact]
    public void WidgetToggle_ReflectsShowTaskbarWidget_AndFlipsOnlyThatConfig() => WpfTestHost.Run(() =>
    {
        using var fixture = new MenuFixture();
        fixture.Config.Update(c =>
        {
            c.System.ShowTaskbarWidget = false;
            c.Lyrics.SyncOffsetSeconds = 0.7;
        });

        var off = fixture.Menu.Build().Single(i => i.Text == "任务栏小组件");
        Assert.False(off.IsChecked);

        off.Invoke!.Invoke();
        Assert.True(fixture.Config.Current.System.ShowTaskbarWidget);
        Assert.Equal(0.7, fixture.Config.Current.Lyrics.SyncOffsetSeconds, precision: 6);

        var on = fixture.Menu.Build().Single(i => i.Text == "任务栏小组件");
        Assert.True(on.IsChecked);

        on.Invoke!.Invoke();
        Assert.False(fixture.Config.Current.System.ShowTaskbarWidget);
        Assert.Equal(0.7, fixture.Config.Current.Lyrics.SyncOffsetSeconds, precision: 6);
    });

    [StaFact]
    public void WidgetToggle_IsChecked_WhenConfigEnablesWidget() => WpfTestHost.Run(() =>
    {
        using var fixture = new MenuFixture();
        fixture.Config.Update(c => c.System.ShowTaskbarWidget = true);

        var widget = fixture.Menu.Build().Single(i => i.Text == "任务栏小组件");
        Assert.True(widget.IsChecked);
    });

    [StaFact]
    public void InvokedActions_DoNotTouchOffsetConfig() => WpfTestHost.Run(() =>
    {
        using var fixture = new MenuFixture();
        fixture.Config.Update(c => c.Lyrics.SyncOffsetSeconds = 0.7);

        foreach (var item in fixture.Menu.Build())
        {
            item.Invoke?.Invoke();
        }

        Assert.Equal(0.7, fixture.Config.Current.Lyrics.SyncOffsetSeconds, precision: 6);
        Assert.Equal(1, fixture.SettingsOpened);
        Assert.Equal(1, fixture.ExitRequested);
        Assert.Equal(1, fixture.UpdatesChecked);
        Assert.False(fixture.Overlay.IsUserVisible);
        Assert.True(fixture.Engine.IsPaused);
    });

    private sealed class MenuFixture : IDisposable
    {
        private readonly TempWorkspace _workspace = new();
        private readonly SmtcSessionHub _hub = new();
        private int _settingsOpened;
        private int _exitRequested;
        private int _updatesChecked;

        public MenuFixture()
        {
            Config = new ConfigService(new ConfigStore(_workspace.ConfigPath), Dispatcher.CurrentDispatcher);
            var overlay = new OverlayManager(new MonitorService(), new GlyphBitmapCache(), Config);
            Overlay = overlay;

            var resolver = new LyricsResolver(new List<ILyricsProvider>());
            Engine = new LyricEngine(
                _hub.CreateView(followAnyPlayer: false),
                resolver,
                new LyricScheduler(),
                overlay,
                Config);

            Menu = new AppMenu(
                Engine,
                overlay,
                Config,
                () => _settingsOpened++,
                () => _exitRequested++,
                () => _updatesChecked++);
        }

        public ConfigService Config { get; }

        public OverlayManager Overlay { get; }

        public LyricEngine Engine { get; }

        public AppMenu Menu { get; }

        public int SettingsOpened => _settingsOpened;

        public int ExitRequested => _exitRequested;

        public int UpdatesChecked => _updatesChecked;

        public void Dispose()
        {
            Engine.Dispose();
            Overlay.Dispose();
            Config.Dispose();
            _hub.DisposeAsync().AsTask().GetAwaiter().GetResult();
            _workspace.Dispose();
        }
    }

    private sealed class TempWorkspace : IDisposable
    {
        public TempWorkspace()
        {
            Root = Path.Combine(
                Path.GetTempPath(),
                "FloatingLyrics.AppMenuTests",
                Guid.NewGuid().ToString("N"));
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
            catch (IOException)
            {
                // A locked temp file must not fail the test.
            }
        }
    }
}
