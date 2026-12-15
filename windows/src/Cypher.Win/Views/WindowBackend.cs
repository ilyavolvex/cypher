using System;
using System.Collections.Generic;
using System.Threading;
using System.Windows.Threading;
using Cypher.Logic.Flow;
using Cypher.Logic.Input;
using Cypher.Logic.Interfaces;
using Cypher.Logic.Model;
using Cypher.Logic.Shell;
using Cypher.Logic.Views;
using Cypher.Win.Input;
using Cypher.Win.Paste;
using Cypher.Win.Shell;

namespace Cypher.Win.Views;

/// <summary>
/// The two windows' view of the running app, over the controller, the model loader, the hotkey
/// hook and the shell. The composition root builds one and hands it to both view models.
/// </summary>
internal sealed class WindowBackend : IWindowBackend
{
    private readonly DictationController _controller;
    private readonly ModelLoader _model;
    private readonly HotkeySource _hotkeys;
    private readonly Dispatcher _dispatcher;
    private readonly Action _openSetup;
    private readonly Action _openShortcutSettings;

    /// <param name="openSetup">Shows the first-run window (the composition root owns it).</param>
    /// <param name="openShortcutSettings">Shows Settings on General.</param>
    public WindowBackend(DictationController controller, ModelLoader model, HotkeySource hotkeys,
                         Action openSetup, Action openShortcutSettings)
    {
        _controller = controller;
        _model = model;
        _hotkeys = hotkeys;
        _dispatcher = Dispatcher.CurrentDispatcher;
        _openSetup = openSetup;
        _openShortcutSettings = openShortcutSettings;
        // Model changes reach the controller's StatusChanged already (DictationController.Start).
        controller.StatusChanged += () => StatusChanged?.Invoke();
        controller.Pasted += (count, text) => Pasted?.Invoke(count, text);
        // Raised on this thread already (HotkeySource posts its events to the dispatcher). Paused
        // while the recorder listens, so a key being recorded is not counted as a press.
        hotkeys.Event += e => { if (e == Logic.Interfaces.HotkeyEvent.Down) ShortcutPressed?.Invoke(); };
    }

    public SetupCheck Setup => _controller.Setup;
    public ModelPhase ModelPhase => _model.Phase;
    public AudioDevice? MicrophoneInUse => _controller.MicrophoneInUse;
    public IReadOnlyList<AudioDevice> InputDevices => _controller.InputDevices;
    public bool MicrophoneBlocked => _controller.MicrophoneBlocked;
    public int CompletedDictations => _controller.CompletedDictations;

    public StartAtLogin StartAtLogin => ShellEnvironment.LoginState switch
    {
        LoginState.On => StartAtLogin.On,
        LoginState.TurnedOffInTaskManager => StartAtLogin.DisabledInTaskManager,
        _ => StartAtLogin.Off,
    };

    public event Action? StatusChanged;
    public event Action<int, string>? Pasted;
    public event Action? ShortcutPressed;

    public void SetHotkey(Shortcut shortcut) => _controller.SetHotkey(shortcut);
    public void PauseHotkey(bool paused) => _controller.PauseHotkey(paused);

    /// <summary>The hook reports on its own thread; the recorder lives on the UI thread.</summary>
    public void BeginShortcutCapture(Action<CaptureOutcome> outcome) =>
        _hotkeys.BeginShortcutCapture(o => _dispatcher.BeginInvoke(() => outcome(o)));

    public void EndShortcutCapture() => _hotkeys.EndShortcutCapture();
    public void SetMicrophone(string? id, string? name) => _controller.SetMicrophone(id, name);

    public void SetStartAtLogin(bool on)
    {
        ShellEnvironment.SetOpenAtLogin(on);
        StatusChanged?.Invoke();
    }

    public void RetryModel() => _model.Load();
    public void OpenPrivacySettings() => _controller.RequestMicrophone();
    public void OpenSetup() => _openSetup();
    public void OpenShortcutSettings() => _openShortcutSettings();

    /// <summary>
    /// History's Copy and the tray's Copy Last Dictation. Goes through the same clipboard writer
    /// as the paste, with the same three markers, so a copied dictation stays out of Win+V
    /// history and the cloud clipboard like a pasted one. Another app can hold the clipboard open
    /// for a moment, so a few short retries before giving up.
    /// </summary>
    public void CopyText(string text)
    {
        // The writer's owner window is created on this (the dispatcher) thread and destroyed
        // with it; Windows then hands clipboard ownership to the system, the text stays.
        using var clipboard = new WinClipboard();
        for (int attempt = 0; attempt < 5; attempt++)
        {
            if (clipboard.TrySetText(text)) return;
            Thread.Sleep(30);
        }
    }

    /// <summary>The engine reads the dictionary on every dictation, so there is nothing to rebuild.</summary>
    public void DictionaryChanged() { }
}
