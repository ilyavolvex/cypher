using Cypher.Core;
using Cypher.Logic.Input;
using Cypher.Logic.Model;
using Cypher.Logic.Tests.Paste;
using Cypher.Logic.Views;

namespace Cypher.Logic.Tests.Views;

// Test list (Mac: GeneralPane.swift, HotkeyRecorder.swift, LanguagePicker.swift, WindowStyle.swift PopupList):
// - rows carry the Mac's words; the not-ready card shows while setup needs the window and leads to it
// - recorder: listening pauses the hold key and captures; a refused key replaces the detail line
//   and keeps listening; an accepted key saves and stops; Escape stops without change; stop clears the refusal
// - the Right Ctrl note shows until the key was seen, and its button switches to Right Alt
// - languages: summary for one, two, three; the line for one or many; the open list puts chosen
//   ones first and keeps its order while ticking; search narrows and highlights the best match;
//   arrows walk; Enter ticks; the last one cannot be unticked; nothing found
// - microphones: Automatic, devices under a rule, an unplugged choice by name; the line names the
//   one in use, or why none; picking saves id and name; arrow keys and Enter in the list
// - start at login, with the Task Manager line; fillers and sounds persist
public class GeneralViewModelTests : IDisposable
{
    private readonly ManualClock _clock = new();
    private readonly TempStores _stores = new();
    private readonly FakeBackend _backend = new();
    private readonly GeneralViewModel _vm;

    public GeneralViewModelTests()
    {
        _backend.Settings = _stores.Settings;
        _vm = new GeneralViewModel(_backend, _stores.Settings);
    }

    public void Dispose() => _stores.Dispose();

    [Fact]
    public void RowsCarryTheMacWords()
    {
        Assert.Equal("Hold the key and speak, let go to paste. Double-tap to keep recording, tap again to stop. Escape cancels.", _vm.ShortcutLine);
        Assert.Equal("Remove fillers and repeats", _vm.FillersTitle);
        Assert.Equal("Drops hesitation sounds and accidental repeated words like “I I”. Your phrasing stays as spoken.", _vm.FillersDetail);
        Assert.Equal("Remove verbal fillers", _vm.VerbalFillersTitle);
        Assert.Equal("Drops punctuated crutches like “you know”, “I mean” and “, like,”.", _vm.VerbalFillersDetail);
        Assert.Equal("Open at login", _vm.StartAtLoginTitle);
        Assert.Equal("Speak any of them. Each dictation is written in the language Cypher hears.", _vm.LanguageLine);
        Assert.Equal(["Right Ctrl"], _vm.Recorder.Keycaps);
        Assert.Equal("Shortcut: Right Ctrl", _vm.Recorder.AutomationName);
    }

    [Fact]
    public void NotReadyCardLeadsToSetup()
    {
        Assert.False(_vm.ShowsNotReady);
        _backend.Blocked = true;
        _vm.Refresh();
        Assert.True(_vm.ShowsNotReady);
        Assert.Equal("Cypher is not ready", _vm.NotReadyTitle);
        Assert.Equal("Finish Setup…", _vm.FinishSetupTitle);
        _vm.FinishSetup.Execute(null);
        Assert.Equal("setup", _backend.Calls[^1]);
        // A model only loading from disk is not something to finish.
        _backend.Blocked = false;
        _backend.Phase = new ModelPhase.Loading();
        Assert.False(_vm.ShowsNotReady);
    }

    [Fact]
    public void RecorderRefusesThenAccepts()
    {
        string? announced = null;
        _vm.Recorder.Announcement += s => announced = s;
        _vm.Recorder.Toggle.Execute(null);
        Assert.True(_vm.Recorder.IsListening);
        Assert.Equal(["pause True", "capture"], _backend.Calls);

        _backend.Capture!(new CaptureOutcome.Refused("Space alone would stop working in other apps. Add Ctrl or Alt."));
        Assert.True(_vm.Recorder.IsListening);
        Assert.True(_vm.ShortcutLineIsNotice);
        Assert.Equal("Space alone would stop working in other apps. Add Ctrl or Alt.", _vm.ShortcutLine);
        Assert.Equal(_vm.ShortcutLine, announced);

        _backend.Capture!(new CaptureOutcome.Accepted(new Shortcut(0x70)));
        Assert.False(_vm.Recorder.IsListening);
        Assert.False(_vm.ShortcutLineIsNotice);
        Assert.Equal(GeneralViewModel.ShortcutDetail, _vm.ShortcutLine);
        Assert.Equal(["F1"], _vm.Recorder.Keycaps);
        Assert.Equal(["pause True", "capture", "hotkey F1", "end capture", "pause False"], _backend.Calls);
    }

    [Fact]
    public void EscapeAndFocusLossStopWithoutChange()
    {
        _vm.Recorder.Toggle.Execute(null);
        _backend.Capture!(new CaptureOutcome.Cancelled());
        Assert.False(_vm.Recorder.IsListening);
        Assert.Equal(Shortcut.RightCtrl, _stores.Settings.Hotkey);

        _vm.Recorder.Toggle.Execute(null);
        _backend.Capture!(new CaptureOutcome.Refused("Escape cancels a dictation. Choose another key."));
        _vm.Recorder.Stop();
        Assert.Null(_vm.Recorder.Refusal);
        Assert.False(_backend.Paused);
        // A second click while listening also stops.
        _vm.Recorder.Toggle.Execute(null);
        _vm.Recorder.Toggle.Execute(null);
        Assert.False(_vm.Recorder.IsListening);
    }

    [Fact]
    public void RightCtrlNoteUntilTheKeyIsSeen()
    {
        Assert.True(_vm.ShowsKeyNote);
        Assert.Equal("No Right Ctrl on this keyboard? Click the shortcut and press another key.", _vm.KeyNote);
        _vm.UseRightAlt.Execute(null);
        Assert.Equal("Right Alt", _stores.Settings.Hotkey.Name);
        Assert.False(_vm.ShowsKeyNote);
        Assert.Equal(["Right Alt"], _vm.Recorder.Keycaps);

        _stores.Settings.Hotkey = Shortcut.RightCtrl;
        _stores.Settings.RightCtrlSeen = true;
        Assert.False(_vm.ShowsKeyNote);
    }

    [Fact]
    public void LanguageSummaries()
    {
        Assert.Equal("English", GeneralViewModel.Summary([DictationLanguage.English]));
        Assert.Equal("English, Russian", GeneralViewModel.Summary([DictationLanguage.English, DictationLanguage.Russian]));
        Assert.Equal("English + 2", GeneralViewModel.Summary([DictationLanguage.English, DictationLanguage.German, DictationLanguage.Russian]));
        Assert.Equal("English, Russian", _vm.LanguageSummary);
    }

    [Fact]
    public void LanguageListOrderSearchAndTicks()
    {
        _vm.OpenLanguages.Execute(null);
        var list = _vm.Languages!;
        Assert.Equal(["English", "Russian", "Bulgarian", "Croatian"], list.Rows.Take(4).Select(r => r.Title));
        Assert.True(list.Rows[0].Ticked && list.Rows[1].Ticked && !list.Rows[2].Ticked);

        // Ticking does not move rows while the list is open.
        list.Toggle(list.Rows[2]);
        Assert.Equal("Bulgarian", list.Rows[2].Title);
        Assert.True(list.Rows[2].Ticked);
        Assert.Equal("English + 2", _vm.LanguageSummary);

        list.Query = "fin";
        Assert.Equal(["Finnish"], list.Rows.Select(r => r.Title));
        Assert.True(list.Rows[0].Highlighted);
        list.Submit();
        Assert.Contains(DictationLanguage.Finnish, _stores.Settings.Languages);

        list.Query = "zzz";
        Assert.True(list.ShowsNothingFound);
        Assert.Equal("No language found", list.NothingFound);
        list.Step(1);
        Assert.Null(list.Highlight);

        list.Query = "";
        list.Step(-1);
        Assert.True(list.Rows[^1].Highlighted);
        list.Step(1);
        Assert.True(list.Rows[^1].Highlighted); // clamped at the end
    }

    [Fact]
    public void LastLanguageCannotBeUnticked()
    {
        _stores.Settings.Languages = [DictationLanguage.English];
        _vm.Refresh();
        Assert.Equal("Tick every language you dictate in.", _vm.LanguageLine);
        _vm.OpenLanguages.Execute(null);
        _vm.Languages!.Toggle(DictationLanguage.English);
        Assert.Equal([DictationLanguage.English], _stores.Settings.Languages);
        // The button toggles the list closed again.
        _vm.OpenLanguages.Execute(null);
        Assert.Null(_vm.Languages);
    }

    [Fact]
    public void MicrophoneOptionsAndLine()
    {
        var options = _vm.MicrophoneOptions;
        Assert.Equal(["Automatic", "Microphone (Realtek Audio)", "USB Microphone"], options.Select(o => o.Title));
        Assert.True(options[1].Separated);
        Assert.False(options[2].Separated);
        Assert.Equal("Automatic", _vm.MicrophoneValue);
        Assert.Equal("Using Microphone (Realtek Audio).", _vm.MicrophoneLine);

        _vm.OpenMicrophones.Execute(null);
        var list = _vm.Microphones!;
        list.Step(1); // first press lands on the current choice
        Assert.True(list.Rows[0].Highlighted);
        list.Step(1);
        Assert.True(list.PickHighlighted());
        Assert.Equal("mic-1", _stores.Settings.MicrophoneId);
        Assert.Equal("Microphone (Realtek Audio)", _stores.Settings.MicrophoneName);
        Assert.Null(_vm.Microphones);

        // Unplugged, the choice stays in the list by its name.
        _backend.Devices = [new("mic-2", "USB Microphone")];
        _backend.InUse = new("mic-2", "USB Microphone");
        Assert.Equal("Microphone (Realtek Audio) (not connected)", _vm.MicrophoneOptions[^1].Title);
        Assert.Equal("Microphone (Realtek Audio) (not connected)", _vm.MicrophoneValue);

        _backend.Devices = [];
        _backend.InUse = null;
        _stores.Settings.MicrophoneName = null;
        var none = _vm.MicrophoneOptions;
        Assert.Equal(["Automatic", "Not connected"], none.Select(o => o.Title));
        Assert.True(none[1].Separated);
        Assert.Equal("No microphone found.", _vm.MicrophoneLine);
        _backend.Blocked = true;
        Assert.Equal("Shown once microphone access is allowed.", _vm.MicrophoneLine);
    }

    [Fact]
    public void ChosenMicrophoneGetsItsNameWhenSeen()
    {
        _stores.Settings.MicrophoneId = "mic-2";
        _vm.Refresh();
        Assert.Equal("USB Microphone", _stores.Settings.MicrophoneName);
    }

    [Fact]
    public void PopupListEnterDoesNothingBeforeAnArrow()
    {
        _vm.OpenMicrophones.Execute(null);
        Assert.False(_vm.Microphones!.PickHighlighted());
        _vm.Microphones.Pick(_vm.Microphones.Rows[2]);
        Assert.Equal("mic-2", _stores.Settings.MicrophoneId);
    }

    [Fact]
    public void StartAtLoginAndTaskManager()
    {
        Assert.False(_vm.StartAtLogin);
        Assert.Null(_vm.StartAtLoginDetail);
        _vm.StartAtLogin = true;
        Assert.True(_vm.StartAtLogin);
        _backend.Login = StartAtLogin.DisabledInTaskManager;
        Assert.False(_vm.StartAtLogin);
        Assert.Equal("Turned off in Task Manager. Switch it on here or under Startup apps there.", _vm.StartAtLoginDetail);
    }

    [Fact]
    public void TogglesPersist()
    {
        _vm.RemoveFillers = false;
        _vm.PlaySounds = false;
        Assert.False(_stores.Settings.RemoveFillers);
        Assert.False(_stores.Settings.PlaySounds);
        Assert.Equal("Speech by NVIDIA Parakeet (CC BY 4.0) via ONNX Runtime.", _vm.Attribution);
    }

    [Fact]
    public void VerbalFillersSwitchIsOffByDefaultAndPersists()
    {
        Assert.False(_vm.RemoveVerbalFillers);
        _vm.RemoveVerbalFillers = true;
        Assert.True(_stores.Settings.RemoveVerbalFillers);
        Assert.True(_vm.RemoveVerbalFillers);
        Assert.True(_vm.RemoveFillers); // its own key: the fillers switch is untouched
    }

    [Fact]
    public void LiveTextSwitchIsOffByDefaultAndPersists()
    {
        Assert.False(_vm.LiveText);
        Assert.Equal("Show text while speaking", _vm.LiveTextTitle);
        Assert.Equal("Your words appear above the pill as you talk. Uses extra processor time.", _vm.LiveTextDetail);
        _vm.LiveText = true;
        Assert.True(_stores.Settings.LiveText);
        Assert.True(_vm.LiveText);
    }
}
