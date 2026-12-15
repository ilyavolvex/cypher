using Cypher.Core;
using Cypher.Logic.Flow;
using Cypher.Logic.Input;
using Cypher.Logic.Interfaces;
using Cypher.Logic.Model;
using Cypher.Logic.Settings;
using Cypher.Logic.Views;

namespace Cypher.Logic.Tests.Views;

/// <summary>The running app as the windows see it, with every call recorded.</summary>
internal sealed class FakeBackend : IWindowBackend
{
    public bool Blocked;
    public ModelPhase Phase = new ModelPhase.Ready();
    public bool Offline;
    public long ModelBytes = 460_000_000;
    public AudioDevice? InUse = new("mic-1", "Microphone (Realtek Audio)");
    public List<AudioDevice> Devices = [new("mic-1", "Microphone (Realtek Audio)"), new("mic-2", "USB Microphone")];
    public StartAtLogin Login = StartAtLogin.Off;
    public int Completed;
    public readonly List<string> Calls = [];
    public Action<CaptureOutcome>? Capture;
    public Shortcut? Hotkey;
    public AppSettings? Settings;
    public bool? Paused;

    public SetupCheck Setup => SetupCheck.From(Blocked, Phase, Offline, ModelBytes);
    public ModelPhase ModelPhase => Phase;
    public AudioDevice? MicrophoneInUse => InUse;
    public IReadOnlyList<AudioDevice> InputDevices => Devices;
    public bool MicrophoneBlocked => Blocked;
    public int CompletedDictations => Completed;
    public StartAtLogin StartAtLogin => Login;

    public event Action? StatusChanged;
    public event Action<int, string>? Pasted;
    public event Action? ShortcutPressed;

    public void RaiseStatus() => StatusChanged?.Invoke();
    public void PressShortcut() => ShortcutPressed?.Invoke();
    public void Paste(string text) => Pasted?.Invoke(++Completed, text);

    public void SetHotkey(Shortcut shortcut)
    {
        Hotkey = shortcut;
        if (Settings is not null) Settings.Hotkey = shortcut;
        Calls.Add($"hotkey {shortcut.Name}");
    }

    public void PauseHotkey(bool paused) { Paused = paused; Calls.Add($"pause {paused}"); }
    public void BeginShortcutCapture(Action<CaptureOutcome> outcome) { Capture = outcome; Calls.Add("capture"); }
    public void EndShortcutCapture() { Capture = null; Calls.Add("end capture"); }
    public void SetMicrophone(string? id, string? name)
    {
        if (Settings is not null) { Settings.MicrophoneId = id; Settings.MicrophoneName = name; }
        Calls.Add($"mic {id ?? "auto"} {name}");
    }
    public void SetStartAtLogin(bool on) { Login = on ? StartAtLogin.On : StartAtLogin.Off; Calls.Add($"login {on}"); }
    public void RetryModel() => Calls.Add("retry");
    public void OpenPrivacySettings() => Calls.Add("privacy");
    public void OpenSetup() => Calls.Add("setup");
    public void OpenShortcutSettings() => Calls.Add("shortcut settings");
    public void CopyText(string text) => Calls.Add($"copy {text}");
    public void DictionaryChanged() => Calls.Add("dictionary");
}

/// <summary>Stores in a fresh temp folder, removed after the test.</summary>
internal sealed class TempStores : IDisposable
{
    public readonly string Folder = Path.Combine(Path.GetTempPath(), "cypher-views-" + Guid.NewGuid().ToString("N"));
    public readonly AppSettings Settings;
    public readonly HistoryStore History;
    public readonly DictionaryStore Dictionary;

    public TempStores()
    {
        Directory.CreateDirectory(Folder);
        Settings = new AppSettings(Path.Combine(Folder, "settings.json"), ["en-US", "ru-RU"], []);
        History = new HistoryStore(Path.Combine(Folder, "history.json"));
        Dictionary = new DictionaryStore(Path.Combine(Folder, "dictionary.json"));
    }

    public void Dispose()
    {
        History.WaitForWrites();
        Directory.Delete(Folder, recursive: true);
    }
}
