using Cypher.Logic.Flow;
using Cypher.Logic.Input;
using Cypher.Logic.Interfaces;
using Cypher.Logic.Model;

namespace Cypher.Logic.Views;

/// <summary>Whether Cypher starts when the user signs in (Mac: <c>SMAppService.mainApp.status</c>).</summary>
public enum StartAtLogin
{
    Off,
    On,
    /// <summary>The Run entry exists but the user switched it off in Task Manager (StartupApproved\Run).</summary>
    DisabledInTaskManager,
}

/// <summary>
/// Everything the two windows need from the running app beyond the three stores. Mac
/// counterpart: the parts of <c>AppModel</c> the window reads and calls. The app's composition
/// root implements it over <c>DictationController</c>, <c>ModelLoader</c>, the hotkey source and
/// the shell (see <c>Cypher.Win.Views.WindowBackend</c>); tests fake it.
/// </summary>
/// <remarks>Every member is used on the UI thread, and <see cref="StatusChanged"/> and <see cref="Pasted"/> are raised there.</remarks>
public interface IWindowBackend
{
    /// <summary>The setup steps (controller's <c>Setup</c>).</summary>
    SetupCheck Setup { get; }
    ModelPhase ModelPhase { get; }
    AudioDevice? MicrophoneInUse { get; }
    IReadOnlyList<AudioDevice> InputDevices { get; }
    bool MicrophoneBlocked { get; }
    int CompletedDictations { get; }
    StartAtLogin StartAtLogin { get; }

    /// <summary>Anything above changed: setup, model phase or progress, devices, start at login.</summary>
    event Action? StatusChanged;
    /// <summary>A dictation was pasted: the count after it and the text as the user reads it.</summary>
    event Action<int, string>? Pasted;

    /// <summary>
    /// The shortcut went down (a fresh press that starts a take). The first-run window uses it to
    /// tell "the key works" from "this keyboard may not have the key". The default never raises,
    /// so a backend that cannot see the key (test fakes, screenshots) needs no change.
    /// </summary>
    event Action? ShortcutPressed { add { } remove { } }

    void SetHotkey(Shortcut shortcut);
    /// <summary>Stops the hold key from dictating while the recorder listens (Mac: <c>pauseHotkey</c>).</summary>
    void PauseHotkey(bool paused);
    /// <summary>Hands every key to the recorder until <see cref="EndShortcutCapture"/>; outcomes arrive on the UI thread.</summary>
    void BeginShortcutCapture(Action<CaptureOutcome> outcome);
    void EndShortcutCapture();
    void SetMicrophone(string? id, string? name);
    void SetStartAtLogin(bool on);
    /// <summary>Starts the model download or load again (Mac: <c>loadModel</c>).</summary>
    void RetryModel();
    /// <summary>Opens Windows' microphone privacy page.</summary>
    void OpenPrivacySettings();
    /// <summary>Shows the first-run window (Mac: <c>onOpenSetup</c>).</summary>
    void OpenSetup();
    /// <summary>Shows Settings on General, where the shortcut is (the try stage's "Change Shortcut…").</summary>
    void OpenShortcutSettings();
    /// <summary>Puts text on the clipboard (History's copy).</summary>
    void CopyText(string text);
    /// <summary>The dictionary changed; the engine may rebuild its word boost.</summary>
    void DictionaryChanged();
}
