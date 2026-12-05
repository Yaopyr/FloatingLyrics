using FloatingLyrics.App.Infrastructure;
using FloatingLyrics.App.Settings.Controls;
using FloatingLyrics.Core.Config;

namespace FloatingLyrics.App.Tests.Settings;

/// <summary>
/// The hotkey save flow: register the three new combinations first, persist only
/// when every one of them succeeded, and otherwise re-register the previously
/// saved combinations as a full rollback. Registration is injected, so these
/// tests never touch the Win32 hotkey table.
/// </summary>
public class HotkeySettingsControllerTests
{
    [Fact]
    public void AllSucceed_PersistsTheNewCombinations()
    {
        var registerCalls = new List<(string Toggle, string Pause, string Settings)>();
        var persisted = new List<AppConfig>();
        var controller = new HotkeySettingsController(
            (toggle, pause, settings) =>
            {
                registerCalls.Add((toggle, pause, settings));
                return Success(toggle, pause, settings);
            },
            config => persisted.Add(config.Clone()),
            () => AppConfig.CreateDefault());

        var result = controller.Save("Ctrl+Alt+L", "Ctrl+Alt+P", "Ctrl+Alt+S");

        Assert.True(result.Succeeded);
        Assert.Empty(result.Failures);
        Assert.Equal(
            [("Ctrl+Alt+L", "Ctrl+Alt+P", "Ctrl+Alt+S")],
            registerCalls);

        var saved = Assert.Single(persisted);
        Assert.Equal("Ctrl+Alt+L", saved.System.ToggleHotkey);
        Assert.Equal("Ctrl+Alt+P", saved.System.PauseHotkey);
        Assert.Equal("Ctrl+Alt+S", saved.System.SettingsHotkey);
    }

    [Fact]
    public void SecondCombinationFails_RollsBackToSavedValuesAndDoesNotPersist()
    {
        var saved = AppConfig.CreateDefault();
        saved.System.ToggleHotkey = "Ctrl+Shift+1";
        saved.System.PauseHotkey = "Ctrl+Shift+2";
        saved.System.SettingsHotkey = "Ctrl+Shift+3";

        var registerCalls = new List<(string Toggle, string Pause, string Settings)>();
        var persistCalls = 0;
        var controller = new HotkeySettingsController(
            (toggle, pause, settings) =>
            {
                registerCalls.Add((toggle, pause, settings));
                if (registerCalls.Count == 1)
                {
                    // The pause combination is taken by another application.
                    return new HotkeyRegistrationResult(
                        toggle,
                        null,
                        settings,
                        [new HotkeyFailure("暂停/恢复歌词", pause, 1409, "已被其他程序占用或无法注册（错误码 1409）")]);
                }

                return Success(toggle, pause, settings);
            },
            _ => persistCalls++,
            () => saved);

        var result = controller.Save("Ctrl+Alt+L", "Ctrl+Alt+P", "Ctrl+Alt+S");

        Assert.False(result.Succeeded);
        Assert.Equal(0, persistCalls);
        Assert.Equal(2, registerCalls.Count);
        Assert.Equal(("Ctrl+Shift+1", "Ctrl+Shift+2", "Ctrl+Shift+3"), registerCalls[1]);

        var failure = Assert.Single(result.Failures);
        Assert.Equal("暂停/恢复歌词", failure.Action);
        Assert.Contains("已回滚", result.Message);
        Assert.Contains("暂停/恢复歌词", result.Message);
    }

    [Fact]
    public void EmptyCombinations_AreValidAndDisableTheHotkeys()
    {
        var persisted = new List<AppConfig>();
        var controller = new HotkeySettingsController(
            (toggle, pause, settings) => Success(toggle, pause, settings),
            config => persisted.Add(config.Clone()),
            () => AppConfig.CreateDefault());

        var result = controller.Save(string.Empty, string.Empty, string.Empty);

        Assert.True(result.Succeeded);
        Assert.Empty(result.Failures);

        var saved = Assert.Single(persisted);
        Assert.Equal(string.Empty, saved.System.ToggleHotkey);
        Assert.Equal(string.Empty, saved.System.PauseHotkey);
        Assert.Equal(string.Empty, saved.System.SettingsHotkey);
    }

    private static HotkeyRegistrationResult Success(string toggle, string pause, string settings) =>
        new(toggle, pause, settings, []);
}
