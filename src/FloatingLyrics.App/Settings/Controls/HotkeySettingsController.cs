using FloatingLyrics.App.Infrastructure;
using FloatingLyrics.Core.Config;

namespace FloatingLyrics.App.Settings.Controls;

/// <summary>Outcome of one "保存热键" pass.</summary>
internal sealed record HotkeySaveResult(
    bool Succeeded,
    string Message,
    IReadOnlyList<HotkeyFailure> Failures);

/// <summary>
/// Applies the three global hotkeys with a full rollback: the new combinations
/// are registered first, the configuration is written only when every one of
/// them succeeded, and otherwise the previously saved combinations are
/// registered again. Registration and persistence are injected so this stays
/// testable without a Win32 hotkey table or a live configuration service.
/// </summary>
internal sealed class HotkeySettingsController
{
    private readonly Func<string, string, string, HotkeyRegistrationResult> _register;
    private readonly Action<AppConfig> _persist;
    private readonly Func<AppConfig> _current;

    /// <param name="register">Registers the three combinations; see <see cref="HotkeyManager.TryRegister"/>.</param>
    /// <param name="persist">
    /// Receives a carrier config whose <c>System</c> hotkey fields hold the new
    /// values; the caller writes them through the configuration service.
    /// </param>
    /// <param name="current">Live configuration used to read the previously saved combinations.</param>
    public HotkeySettingsController(
        Func<string, string, string, HotkeyRegistrationResult> register,
        Action<AppConfig> persist,
        Func<AppConfig> current)
    {
        _register = register ?? throw new ArgumentNullException(nameof(register));
        _persist = persist ?? throw new ArgumentNullException(nameof(persist));
        _current = current ?? throw new ArgumentNullException(nameof(current));
    }

    public HotkeySaveResult Save(string toggle, string pause, string settings)
    {
        var result = _register(toggle, pause, settings);
        if (!result.AllSucceeded)
        {
            // A partial registration must not leave the running app with a mix of
            // new and old hotkeys, so restore the persisted set as a whole.
            var saved = _current().System;
            _register(saved.ToggleHotkey, saved.PauseHotkey, saved.SettingsHotkey);
            return new HotkeySaveResult(false, BuildFailureMessage(result.Failures), result.Failures);
        }

        var updated = new AppConfig();
        updated.System.ToggleHotkey = toggle;
        updated.System.PauseHotkey = pause;
        updated.System.SettingsHotkey = settings;
        _persist(updated);
        return new HotkeySaveResult(true, "热键已保存并生效", []);
    }

    private static string BuildFailureMessage(IReadOnlyList<HotkeyFailure> failures)
    {
        var details = string.Join(
            "；",
            failures.Select(failure => $"{failure.Action}“{failure.Combination}”：{failure.Message}"));
        return $"热键未保存，已回滚：{details}";
    }
}
