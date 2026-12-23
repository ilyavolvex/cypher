using Cypher.Core;
using Cypher.Logic.Diagnostics;
using Cypher.Logic.Flow;
using Cypher.Logic.Input;
using Cypher.Logic.Interfaces;
using Cypher.Logic.Model;
using Cypher.Logic.Paste;
using Cypher.Logic.Settings;
using Cypher.Logic.Tests.Paste;

namespace Cypher.Logic.Tests.Flow;

/// <summary>
/// A whole app around one <see cref="DictationController"/>: every interface faked, one shared
/// script of what happened at which millisecond, and a clock that only moves when told. Tests
/// read like a timeline: press, advance, speak, release, then compare the script.
/// </summary>
internal sealed class FlowRig : IDisposable
{
    public readonly ManualClock Clock = new();
    public readonly List<string> Script = [];
    public readonly string Folder = Path.Combine(Path.GetTempPath(), "cypher-flow-" + Guid.NewGuid().ToString("N"));
    public readonly FakeHotkeys Hotkeys;
    public readonly FakeRecorder Recorder;
    public readonly FakePaster Paster;
    public readonly FakeProbe Probe;
    public readonly FakeTranscriber Transcriber;
    public readonly AppSettings Settings;
    public readonly HistoryStore History;
    public readonly DictionaryStore Dictionary;
    public readonly PasteMemory Memory = new();
    public readonly ModelLoader Model;
    public readonly DictationController Controller;

    /// <param name="hotkeys">Replaces <see cref="Hotkeys"/> as the controller's source (the real matcher in the lock tests).</param>
    /// <param name="liveText">The live text view (1.1.0 tests); none by default, as before.</param>
    public FlowRig(bool modelReady = true, IHotkeySource? hotkeys = null, ILiveText? liveText = null)
    {
        Directory.CreateDirectory(Folder);
        Hotkeys = new FakeHotkeys(this);
        Recorder = new FakeRecorder(this);
        Paster = new FakePaster(this);
        Probe = new FakeProbe(this);
        Transcriber = new FakeTranscriber(this) { LoadCompletes = modelReady };
        Settings = new AppSettings(Path.Combine(Folder, "settings.json"), ["en-US"], []);
        History = new HistoryStore(Path.Combine(Folder, "history.json"));
        Dictionary = new DictionaryStore(Path.Combine(Folder, "dictionary.json"));
        var toast = new FakeToast(this);
        Model = new ModelLoader(new ModelDownloader(new HttpClient()), new ModelManifest("test", []), Path.Combine(Folder, "model"), Transcriber, toast);
        Controller = new DictationController(Settings, History, Dictionary, hotkeys ?? Hotkeys, Recorder, Paster, Memory, Probe,
                                             new FakePill(this), new FakeSounds(this), toast, Clock, Transcriber, Model,
                                             new TimingLog(Path.Combine(Folder, "timing.log"), enabled: false, Clock), liveText: liveText);
        Controller.OpenSetup = () => Log("open setup");
        Controller.Start();
        Script.Clear();
    }

    public void Log(string what) => Script.Add($"{Math.Round(Clock.Now * 1000)} {what}");

    public void Ms(double ms) => Clock.AdvanceMs(ms);

    public void Down() { Hotkeys.IsHolding = true; Hotkeys.Raise(HotkeyEvent.Down); }
    public void Up() { Hotkeys.IsHolding = false; Hotkeys.Raise(HotkeyEvent.Up); }
    public void Escape() { Hotkeys.IsHolding = false; Hotkeys.Raise(HotkeyEvent.Escape); }
    public void OtherKey() => Hotkeys.Raise(HotkeyEvent.OtherKey);
    public void KeyBetween() => Hotkeys.Raise(HotkeyEvent.KeyBetween);
    public void Flow() => Recorder.RaiseFlowing(Recorder.LastSession);

    /// <summary>The usual dictation: press, audio at 30 ms, hold, release, let everything finish.</summary>
    public void Dictate(string engineText, double holdMs = 1000)
    {
        Transcriber.NextText = engineText;
        Down();
        Ms(30);
        Flow();
        Ms(holdMs - 30);
        Up();
        Ms(100);
    }

    public void Dispose()
    {
        Controller.Stop();
        History.WaitForWrites();
        try { Directory.Delete(Folder, recursive: true); } catch (IOException) { }
    }
}

internal sealed class FakeHotkeys(FlowRig rig) : IHotkeySource
{
    public Shortcut Shortcut { get; set; } = Shortcut.RightCtrl;
    public event Action<HotkeyEvent>? Event;
    public bool Start() { IsRunning = true; return true; }
    public void Stop() => IsRunning = false;
    public bool IsRunning { get; private set; }
    public bool IsHolding { get; set; }
    public bool IsPaused { get; set; }
    public void EndHold() { IsHolding = false; rig.Log("hotkeys end hold"); }
    public bool IsLocked { get; private set; }
    public bool Locked { set { IsLocked = value; rig.Log($"hotkeys locked {value.ToString().ToLowerInvariant()}"); } }
    public void Raise(HotkeyEvent e) => Event?.Invoke(e);
}

internal sealed class FakeRecorder(FlowRig rig) : IRecorder
{
    public event Action<int>? Flowing;
    public event Action<AudioDevice?, IReadOnlyList<AudioDevice>>? DevicesChanged;
    public event Action<int>? Blocked;
    public bool IsBlockedBySettings { get; set; }
    public Exception? StartError { get; set; }
    public int LastSession { get; private set; }
    /// <summary>Seconds of the take that were voiced; the whole take by default.</summary>
    public double? Voiced { get; set; }
    private double _startedAt;

    public void OpenPrivacySettings() => rig.Log("recorder open privacy settings");
    public void Select(string? preferredId) => rig.Log($"recorder select {preferredId ?? "automatic"}");

    public Task StartAsync(int session)
    {
        LastSession = session;
        _startedAt = rig.Clock.Now;
        rig.Log($"recorder start {session}");
        return StartError is { } e ? Task.FromException(e) : Task.CompletedTask;
    }

    public Task<(Recording Recording, RecorderTiming Timing)> StopAsync()
    {
        rig.Log("recorder stop");
        var length = rig.Clock.Now - _startedAt;
        var recording = new Recording(new float[16], TimeSpan.FromSeconds(length), TimeSpan.FromSeconds(Voiced ?? length));
        return Task.FromResult((recording, new RecorderTiming()));
    }

    public Exception? CancelError { get; set; }

    public Task<RecorderTiming> CancelAsync()
    {
        rig.Log("recorder cancel");
        return CancelError is { } e ? Task.FromException<RecorderTiming>(e) : Task.FromResult(new RecorderTiming());
    }

    public (float[] Samples, double SampleRate)? TakeNewAudio() => null;

    /// <summary>
    /// The live text's audio: 16 kHz from the start of the take to now, each sample holding its
    /// own index, so a test can see that every sample was handed over once and in order.
    /// </summary>
    public float[] SamplesSince(int session, int start)
    {
        if (session != LastSession) return [];
        int count = (int)Math.Round((rig.Clock.Now - _startedAt) * 16000);
        return start >= count ? [] : Enumerable.Range(start, count - start).Select(i => (float)i).ToArray();
    }

    public void RaiseFlowing(int session) => Flowing?.Invoke(session);
    public void RaiseBlocked(int session) => Blocked?.Invoke(session);
    public void RaiseDevices(AudioDevice? inUse) => DevicesChanged?.Invoke(inUse, inUse is null ? [] : [inUse]);
}

internal sealed class FakePaster(FlowRig rig) : IPaster
{
    public PasteBlocker? Blocker { get; set; }
    /// <summary>The next paste reports the user's old clipboard as too large to keep.</summary>
    public bool LoseClipboard { get; set; }
    public List<string> Pasted { get; } = [];
    public bool HasPendingRestore { get; set; }

    public Task<PasteOutcome> PasteAsync(string text, string? clipboardText = null)
    {
        rig.Log($"paste [{text}] clipboard [{clipboardText}]");
        if (Blocker is null) Pasted.Add(text);
        var lost = LoseClipboard && Blocker is null;
        LoseClipboard = false;
        return Task.FromResult(new PasteOutcome(Blocker, lost));
    }

    public Task FinishRestoreAsync()
    {
        rig.Log("paster finish restore");
        return Task.CompletedTask;
    }
}

internal sealed class FakeProbe(FlowRig rig) : IContextProbe
{
    public ContextRead Next { get; set; } = ContextRead.Unknown("notepad");
    /// <summary>When set, the next read stays running until the test completes it.</summary>
    public TaskCompletionSource<ContextRead>? Hold { get; set; }
    public Exception? StartError { get; set; }

    public PendingContextRead Start()
    {
        rig.Log("probe read");
        if (StartError is { } e) throw e;
        var finished = Hold?.Task ?? Task.FromResult(Next);
        Hold = null;
        return new PendingContextRead(Next.App, rig.Clock.Now, finished);
    }
}

internal sealed class FakePill(FlowRig rig) : IPill
{
    public Func<(float[] Samples, double SampleRate)?>? AudioSource { set { } }
    public bool Locked { set => rig.Log($"pill locked {value.ToString().ToLowerInvariant()}"); }
    public void Show() => rig.Log("pill show");
    public void ShowStarting() => rig.Log("pill starting");
    public void ShowProcessing(int dictation) => rig.Log($"pill processing {dictation}");
    public void EndProcessing(int dictation) => rig.Log($"pill end {dictation}");
    public void Hide(bool immediately = false) => rig.Log(immediately ? "pill hide at once" : "pill hide");
}

internal sealed class FakeSounds(FlowRig rig) : ISounds
{
    public void PlayStart() => rig.Log("sound start");
    public void PlayStop() => rig.Log("sound stop");
}

internal sealed class FakeToast(FlowRig rig) : IToast
{
    public Action? LastClick { get; private set; }
    public void Show(string message, Action? onClick = null)
    {
        LastClick = onClick;
        rig.Log($"toast {message}" + (onClick is null ? "" : " (clickable)"));
    }
}

internal sealed class FakeTranscriber(FlowRig rig) : ITranscriber
{
    public bool LoadCompletes { get; set; } = true;
    public string NextText { get; set; } = "";
    public LanguageChoice.Decision? NextDecision { get; set; }
    /// <summary>When set, the next transcription waits for the test to complete it.</summary>
    public TaskCompletionSource<Transcription>? Hold { get; set; }
    public bool Fail { get; set; }
    public List<(IReadOnlyList<DictationLanguage> Languages, (DictationLanguage, DateTimeOffset)? Previous)> Calls { get; } = [];
    /// <summary>Live text (1.1.0): what StartPreview hands out; null means no preview, as before.</summary>
    public ILivePreview? Preview { get; set; }
    public ILivePreview? StartPreview(IReadOnlyList<DictationLanguage> languages)
    {
        if (Preview is not null) rig.Log("preview start");
        return Preview;
    }

    public Task LoadAsync(string modelFolder, CancellationToken cancellation = default) =>
        LoadCompletes ? Task.CompletedTask : new TaskCompletionSource().Task;

    public Task<Transcription> TranscribeAsync(float[] samples, IReadOnlyList<DictationLanguage> languages,
                                               (DictationLanguage Language, DateTimeOffset At)? previous)
    {
        rig.Log("transcribe");
        Calls.Add((languages, previous));
        if (Fail) return Task.FromException<Transcription>(new InvalidOperationException("engine"));
        if (Hold is { } hold) { Hold = null; return hold.Task; }
        return Task.FromResult(new Transcription(NextText, NextDecision, 1, 0));
    }
}
