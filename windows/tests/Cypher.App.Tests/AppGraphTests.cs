using System.Net;
using System.Security.Cryptography;
using Cypher.Core;
using Cypher.Logic.Flow;
using Cypher.Logic.Input;
using Cypher.Logic.Interfaces;
using Cypher.Logic.Language;
using Cypher.Logic.Model;
using Cypher.Logic.Settings;
using Cypher.Logic.Shell;
using Cypher.Logic.Views;

namespace Cypher.App.Tests;

// The whole object graph as Program builds it (AppGraph.Build, AppShell), with fakes only for the
// Windows-only leaves, driven on one thread the way the WPF dispatcher drives it:
// - first launch: the model is missing, the first-run window opens with focus at once, the
//   model downloads (through the real downloader, from a fake server) and loads, the window
//   comes forward for the try stage, and the setup view model shows that stage
// - one full dictation: key down, audio, the click and the pill, key up, transcription, paste,
//   history, the tray's Copy Last Dictation; the name tagger keeps a name's capital
// - Settings opened and closed twice with one view model; a shortcut change reaches the hook
//   and the tray line; the sounds switch takes effect on the next dictation
// - a second launch opens Settings once setup is done; a second launch with the model missing opens setup
// - closing setup while something is missing keeps it closed until the menu asks
// - a returning launch (model on disk) opens no window at all
// - quit finishes a dictation in progress and pastes it before the message loop ends
public sealed class AppGraphTests : IDisposable
{
    private readonly TestDispatcher _dispatcher = new();
    private readonly ManualClock _clock = new();
    private readonly string _folder = Path.Combine(Path.GetTempPath(), "cypher-graph-" + Guid.NewGuid().ToString("N"));

    public void Dispose()
    {
        try { Directory.Delete(_folder, recursive: true); } catch (IOException) { }
    }

    private (FakePlatform Platform, AppGraph Graph, FakeUi Ui, FakeSystem System, AppShell Shell) Launch(bool modelOnDisk = false)
    {
        var platform = new FakePlatform(_clock, _folder);
        if (modelOnDisk) platform.PlaceModel();
        var graph = AppGraph.Build(platform);
        var ui = new FakeUi(graph, _clock);
        var system = new FakeSystem();
        var shell = new AppShell(graph, ui, system);
        ui.Shell = shell;
        shell.Start();
        return (platform, graph, ui, system, shell);
    }

    [Fact]
    public void FirstLaunchSetupDictationSettingsAndQuit()
    {
        var (platform, graph, ui, system, shell) = Launch();

        // First launch: the window is there at once, with the keyboard.
        Assert.Equal(["tray refresh", "setup with focus"], ui.Log);
        Assert.True(system.Started);
        Assert.True(platform.Hotkeys.IsRunning);
        Assert.Equal(TrayCommand.FinishSetup, TrayMenu.OnSecondLaunch(graph.TrayState));

        // The real downloader fetches the one file, checks its hash, the model loads.
        _dispatcher.RunUntil(() => graph.Model.Phase is ModelPhase.Ready);
        Assert.True(graph.Controller.Setup.IsComplete);
        Assert.Contains("setup to the front", ui.Log);
        Assert.Equal(1, platform.Transcriber.Loads);
        Assert.True(ui.SetupModel!.IsComplete);
        Assert.Equal("Hold Right Ctrl and speak", graph.TrayState.StatusLine);

        // One dictation, the way the hook and the microphone report it.
        Dictate(platform, "Anna sent the file");
        Assert.Equal(["start", "stop"], platform.Sounds.Played);
        Assert.Single(platform.Paster.Pasted);
        Assert.StartsWith("Anna sent the file", platform.Paster.Pasted[0]);
        var said = graph.History.Items[0].Text;
        Assert.Equal(platform.Paster.Pasted[0].Trim(), said);
        ui.ChooseTray(TrayCommand.CopyLastDictation);
        Assert.Equal(said, ui.Copied);

        // The try field gets the words, the window says so, Done closes it.
        ui.SetupModel.TryText = said;
        Assert.Equal("That is all there is to it. Cypher lives in the tray.", ui.SetupModel.Footer);
        ui.SetupModel.Done.Execute(null);
        Assert.False(shell.SetupVisible);

        // Mid-sentence, a first word loses its capital unless it is a name: the tagger is wired.
        platform.Probe.Context = new Cypher.Core.Joiner.Context.Known("I think ");
        Dictate(platform, "London is cold");
        Assert.StartsWith("London is cold", platform.Paster.Pasted[1]);
        Dictate(platform, "Then it rained");
        Assert.StartsWith("then it rained", platform.Paster.Pasted[2]);
        platform.Probe.Context = new Cypher.Core.Joiner.Context.Unknown();

        // Settings twice, one view model; a shortcut change and the sounds switch take effect.
        ui.ChooseTray(TrayCommand.Settings);
        Assert.Equal(1, ui.SettingsOpen);
        ui.CloseSettings();
        ui.ChooseTray(TrayCommand.Settings);
        var settings = ui.SettingsModel!;
        Assert.Same(settings, ui.SettingsModel);
        settings.General.PlaySounds = false;
        ui.Backend!.SetHotkey(new Shortcut(Vk.RMenu));
        Assert.Equal(new Shortcut(Vk.RMenu), platform.Hotkeys.Shortcut);
        Assert.Equal("Hold Right Alt and speak", graph.TrayState.StatusLine);
        Assert.Contains("tray refresh", ui.Log);
        ui.CloseSettings();
        platform.Sounds.Played.Clear();
        Dictate(platform, "Quiet one");
        Assert.Empty(platform.Sounds.Played);

        // A second launch with setup done opens Settings.
        ui.Log.Clear();
        system.SecondLaunch!();
        Assert.Equal(["settings"], ui.Log);

        // About goes to the window that shows it.
        ui.ChooseTray(TrayCommand.About);
        Assert.Contains("about", ui.Log);

        // Quit with a dictation in progress: it is finished and pasted first.
        platform.Hotkeys.Press();
        platform.Recorder.Flow();
        _clock.Advance(1, _dispatcher);
        ui.ChooseTray(TrayCommand.Quit);
        for (int i = 0; i < 100 && !ui.Exited; i++)
        {
            _dispatcher.RunUntil(() => true);
            Thread.Sleep(5);
            _clock.Advance(0.05, _dispatcher);
        }
        Assert.True(ui.Exited);
        Assert.Equal(5, platform.Paster.Pasted.Count);
        Assert.False(platform.Hotkeys.IsRunning);
        Assert.False(system.Started);
    }

    [Fact]
    public void ReturningLaunchShowsNothingAndSecondLaunchGoesWhereNeeded()
    {
        var (platform, graph, ui, system, _) = Launch(modelOnDisk: true);
        Assert.DoesNotContain(ui.Log, l => l.StartsWith("setup", StringComparison.Ordinal));
        _dispatcher.RunUntil(() => graph.Model.Phase is ModelPhase.Ready);
        Assert.DoesNotContain(ui.Log, l => l.StartsWith("setup", StringComparison.Ordinal));
        Assert.Equal(0, platform.Http.Requests);
        // 1.1.1: a returning launch settles first; nothing opens by itself before that.
        _clock.Advance(SetupWindowPolicy.SettleTime.TotalSeconds, _dispatcher);
        Assert.DoesNotContain(ui.Log, l => l.StartsWith("setup", StringComparison.Ordinal));

        // The microphone switch goes off: the window shows itself without the keyboard.
        platform.Recorder.BlockedBySettings = true;
        _clock.Advance(0.6, _dispatcher);
        Assert.Contains("setup without focus", ui.Log);

        // Closed by hand while the switch is still off: not pushed back on the next change.
        ui.CloseSetup();
        ui.Log.Clear();
        platform.Recorder.BlockedBySettings = false;
        _clock.Advance(0.6, _dispatcher);
        platform.Recorder.BlockedBySettings = true;
        _clock.Advance(0.6, _dispatcher);
        Assert.DoesNotContain("setup without focus", ui.Log);

        // A second launch asks for it: setup, with the keyboard.
        system.SecondLaunch!();
        Assert.Contains("setup with focus", ui.Log);
    }

    [Fact]
    public void OfflineFirstLaunchWaitsAndResumesWhenTheConnectionReturns()
    {
        var platform = new FakePlatform(_clock, _folder);
        platform.Http.Offline = true;
        var graph = AppGraph.Build(platform);
        var ui = new FakeUi(graph, _clock);
        var system = new FakeSystem { IsOffline = true };
        var shell = new AppShell(graph, ui, system);
        ui.Shell = shell;
        shell.Start();
        _dispatcher.RunUntil(() => graph.Model.Phase is ModelPhase.Failed);
        Assert.Equal("Waiting for a connection", graph.TrayState.StatusLine);

        platform.Http.Offline = false;
        system.ConnectionChanged!(false);
        _dispatcher.RunUntil(() => graph.Model.Phase is ModelPhase.Ready);
    }

    private void Dictate(FakePlatform platform, string words)
    {
        platform.Transcriber.Next = words;
        int before = platform.Paster.Pasted.Count;
        platform.Hotkeys.Press();
        platform.Recorder.Flow();
        _clock.Advance(1.2, _dispatcher);
        platform.Hotkeys.Release();
        _dispatcher.RunUntil(() => platform.Paster.Pasted.Count > before);
        // The clipboard restore and the pill's end.
        _clock.Advance(1, _dispatcher);
    }
}

// Fakes for the Windows-only leaves.

internal sealed class FakePlatform : IPlatform
{
    public static readonly byte[] ModelBytes = Enumerable.Range(0, 4096).Select(i => (byte)i).ToArray();

    public FakePlatform(IClock clock, string folder)
    {
        Clock = clock;
        Data = DataLocations.For(Path.Combine(folder, "roaming"), Path.Combine(folder, "local"));
        Manifest = new ModelManifest("test-model",
            [new ModelFile("model.bin", "https://example.invalid/model.bin", ModelBytes.Length, Convert.ToHexStringLower(SHA256.HashData(ModelBytes)))]);
        Http = new FakeHttp(ModelBytes);
    }

    public IClock Clock { get; }
    public DataLocations Data { get; }
    public string LanguageFolder => Paths.Language;
    public IReadOnlyList<string> UserLanguages => ["en-US"];
    public ModelManifest Manifest { get; }
    public FakeHttp Http { get; }
    HttpClient IPlatform.Http => new(Http);

    public FakeTranscriber Transcriber { get; } = new();
    public FakeHotkeys Hotkeys { get; } = new();
    public FakeRecorder Recorder { get; } = new();
    public FakePaster Paster { get; } = new();
    public FakeProbe Probe { get; } = new();
    public FakeSounds Sounds { get; } = new();
    public List<string> Toasts { get; } = [];
    /// <summary>The live text view (1.1.0); its log is the order of its calls.</summary>
    public FakeLiveText LiveText { get; } = new();

    public void PlaceModel()
    {
        var folder = Data.ModelFolder(Manifest.Name);
        Directory.CreateDirectory(folder);
        File.WriteAllBytes(Path.Combine(folder, "model.bin"), ModelBytes);
    }

    ITranscriber IPlatform.Transcriber(RealWords words, Func<IReadOnlyList<DictationLanguage>> selection) => Transcriber;
    IToast IPlatform.Toast() => new FakeToast(Toasts);
    IHotkeySource IPlatform.Hotkeys(Shortcut shortcut) { Hotkeys.Shortcut = shortcut; return Hotkeys; }
    IRecorder IPlatform.Recorder() => Recorder;
    IPaster IPlatform.Paster() => Paster;
    IContextProbe IPlatform.Probe() => Probe;
    IPill IPlatform.Pill() => new FakePill();
    ISounds? IPlatform.Sounds() => Sounds;
    ILiveText? IPlatform.LiveText() => LiveText;
}

/// <summary>Serves the one model file; work happens on a pool thread, as a real response does.</summary>
internal sealed class FakeHttp(byte[] body) : HttpMessageHandler
{
    public bool Offline;
    public int Requests;

    protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
    {
        await Task.Yield();
        Interlocked.Increment(ref Requests);
        if (Offline) throw new HttpRequestException("no network");
        return new HttpResponseMessage(HttpStatusCode.OK) { Content = new ByteArrayContent(body) };
    }
}

internal sealed class FakeTranscriber : ITranscriber
{
    public int Loads;
    public string Next = "";
    /// <summary>Live text (1.1.0): previews started, the preview each final transcription was given, and a failing final.</summary>
    public readonly List<FakePreview> Previews = [];
    public readonly List<ILivePreview?> FinalPreviews = [];
    public bool Fail;

    public ILivePreview? StartPreview(IReadOnlyList<DictationLanguage> languages)
    {
        Previews.Add(new FakePreview());
        return Previews[^1];
    }

    public Task<Transcription> TranscribeAsync(float[] samples, IReadOnlyList<DictationLanguage> languages,
                                               (DictationLanguage Language, DateTimeOffset At)? previous, ILivePreview? preview)
    {
        FinalPreviews.Add(preview);
        return TranscribeAsync(samples, languages, previous);
    }

    public async Task LoadAsync(string modelFolder, CancellationToken cancellation = default)
    {
        await Task.Run(() => Loads++, cancellation);
    }

    public async Task<Transcription> TranscribeAsync(float[] samples, IReadOnlyList<DictationLanguage> languages,
                                                     (DictationLanguage Language, DateTimeOffset At)? previous)
    {
        var text = Next;
        // Off the controller's thread, like the engine.
        await Task.Run(() => { });
        if (Fail) throw new InvalidOperationException("engine");
        return new Transcription(text, null, 1, 0);
    }
}

internal sealed class FakeHotkeys : IHotkeySource
{
    public Shortcut Shortcut { get; set; } = Shortcut.RightCtrl;
    public event Action<HotkeyEvent>? Event;
    public bool IsRunning { get; private set; }
    public bool IsHolding { get; private set; }
    public bool IsPaused { get; set; }
    public bool Start() => IsRunning = true;

    public void Stop()
    {
        IsRunning = false;
        if (IsHolding) { IsHolding = false; Event?.Invoke(HotkeyEvent.Up); }
    }

    public void EndHold() => IsHolding = false;
    public void Press() { IsHolding = true; Event?.Invoke(HotkeyEvent.Down); }
    public void Escape() { IsHolding = false; Event?.Invoke(HotkeyEvent.Escape); }
    public void OtherKey() => Event?.Invoke(HotkeyEvent.OtherKey);

    public void Release()
    {
        if (!IsHolding) return;
        IsHolding = false;
        Event?.Invoke(HotkeyEvent.Up);
    }
}

internal sealed class FakeRecorder : IRecorder
{
    private int _session;
    public bool BlockedBySettings;

    public event Action<int>? Flowing;
    public event Action<AudioDevice?, IReadOnlyList<AudioDevice>>? DevicesChanged;
    public event Action<int>? Blocked;
    public bool IsBlockedBySettings => BlockedBySettings;
    public void OpenPrivacySettings() { }
    public void Select(string? preferredId) => DevicesChanged?.Invoke(new AudioDevice("mic", "Microphone"), [new AudioDevice("mic", "Microphone")]);

    public Task StartAsync(int session)
    {
        _session = session;
        return Task.CompletedTask;
    }

    /// <summary>The first real audio of the current take.</summary>
    public void Flow() => Flowing?.Invoke(_session);

    public Task<(Recording Recording, RecorderTiming Timing)> StopAsync()
    {
        var samples = Enumerable.Repeat(0.1f, 16_000).ToArray();
        return Task.FromResult((new Recording(samples, TimeSpan.FromSeconds(1), TimeSpan.FromSeconds(1)), new RecorderTiming()));
    }

    public Task<RecorderTiming> CancelAsync() => Task.FromResult(new RecorderTiming());
    public (float[] Samples, double SampleRate)? TakeNewAudio() => null;
    /// <summary>Live text reads: (session, start) of each.</summary>
    public readonly List<(int Session, int Start)> SampleReads = [];
    public float[] SamplesSince(int session, int start)
    {
        SampleReads.Add((session, start));
        return session == _session ? new float[16_000] : [];
    }
    public void RaiseBlocked() => Blocked?.Invoke(_session);
}

internal sealed class FakePaster : IPaster
{
    public readonly List<string> Pasted = [];
    public bool HasPendingRestore => false;
    public Task FinishRestoreAsync() => Task.CompletedTask;

    public Task<PasteOutcome> PasteAsync(string text, string? clipboardText = null)
    {
        Pasted.Add(text);
        return Task.FromResult(PasteOutcome.Pasted);
    }
}

internal sealed class FakeProbe : IContextProbe
{
    public Cypher.Core.Joiner.Context Context = new Cypher.Core.Joiner.Context.Unknown();

    public PendingContextRead Start() =>
        new("notepad", 0, Task.FromResult(ContextRead.Unknown("notepad") with { Context = Context }));
}

internal sealed class FakePill : IPill
{
    public Func<(float[] Samples, double SampleRate)?>? AudioSource { set { } }
    public void Show() { }
    public void ShowStarting() { }
    public void ShowProcessing(int dictation) { }
    public void EndProcessing(int dictation) { }
    public void Hide(bool immediately = false) { }
}

internal sealed class FakeSounds : ISounds
{
    public readonly List<string> Played = [];
    public void PlayStart() => Played.Add("start");
    public void PlayStop() => Played.Add("stop");
}

internal sealed class FakeToast(List<string> shown) : IToast
{
    public void Show(string message, Action? onClick = null) => shown.Add(message);
}

/// <summary>The test raises the network and second launch itself; the paste memory's inputs are covered by the Logic tests.</summary>
internal sealed class FakeSystem : ISystemEvents
{
    public bool Started;
    public Action<bool>? ConnectionChanged;
    public Action? SecondLaunch;
    event Action<int, bool>? ISystemEvents.KeyDown { add { } remove { } }
    event Action? ISystemEvents.Click { add { } remove { } }
    event Action? ISystemEvents.AppSwitch { add { } remove { } }
    event Action<bool>? ISystemEvents.ConnectionChanged { add => ConnectionChanged += value; remove => ConnectionChanged -= value; }
    event Action? ISystemEvents.SecondLaunch { add => SecondLaunch += value; remove => SecondLaunch -= value; }
    public bool IsOffline { get; init; }
    public void Start() => Started = true;
    public void Stop() => Started = false;
}

/// <summary>
/// The windows as the shell drives them. Like the real WinUi: one Settings view model for every
/// Settings window, a new setup view model for each first-run window (the Mac builds a new
/// SetupView each time), both over a window backend made the way Cypher.Win.Views.WindowBackend is.
/// </summary>
internal sealed class FakeUi(AppGraph graph, IClock clock) : IAppUi
{
    public readonly List<string> Log = [];
    public AppShell? Shell;
    public string? Copied;
    public bool Exited;
    public int SettingsOpen;
    public SetupViewModel? SetupModel;
    public SettingsViewModel? SettingsModel;
    public TestBackend? Backend;

    public event Action? SetupClosed;
    public event Action? SetupTouched;
    public event Action<TrayCommand>? TrayCommandChosen;

    private TestBackend TheBackend => Backend ??= new TestBackend(graph, () => Shell!.OpenSetup(), () => ShowSettings(Pane.General));

    public void ShowSetup(bool activate)
    {
        Log.Add(activate ? "setup with focus" : "setup without focus");
        if (SetupModel is null)
        {
            SetupModel = new SetupViewModel(TheBackend, graph.Settings, clock);
            SetupModel.CloseRequested += CloseSetup;
        }
    }

    public void CloseSetup()
    {
        // Like Window.Close on a closed window: nothing.
        if (SetupModel is null) return;
        Log.Add("setup closed");
        SetupModel = null;
        SetupClosed?.Invoke();
    }

    /// <summary>A click or a key in the first-run window.</summary>
    public void TouchSetup() => SetupTouched?.Invoke();

    public void FrontSetupIfOpen() => Log.Add("setup to the front");

    public void ShowSettings(Pane? pane = null)
    {
        Log.Add("settings");
        SettingsModel ??= new SettingsViewModel(TheBackend, graph.Settings, graph.Dictionary, graph.History, clock, "Version 1.0.0", "HH:mm");
        if (pane is { } p) SettingsModel.Pane = p;
        SettingsOpen++;
        SettingsModel.Activated();
    }

    public void CloseSettings()
    {
        SettingsModel!.Deactivated();
        SettingsOpen--;
    }

    public void ShowAbout() => Log.Add("about");
    public void RefreshTray() => Log.Add("tray refresh");
    public void CopyText(string text) => Copied = text;
    public void Exit() => Exited = true;
    public void ChooseTray(TrayCommand command) => TrayCommandChosen?.Invoke(command);
}

/// <summary>Cypher.Win.Views.WindowBackend over the graph, with the shell parts (login, clipboard, capture) left out.</summary>
internal sealed class TestBackend : IWindowBackend
{
    private readonly AppGraph _graph;
    private readonly Action _openSetup, _openShortcutSettings;

    public TestBackend(AppGraph graph, Action openSetup, Action openShortcutSettings)
    {
        _graph = graph;
        _openSetup = openSetup;
        _openShortcutSettings = openShortcutSettings;
        graph.Controller.StatusChanged += () => StatusChanged?.Invoke();
        graph.Controller.Pasted += (count, text) => Pasted?.Invoke(count, text);
    }

    public SetupCheck Setup => _graph.Controller.Setup;
    public ModelPhase ModelPhase => _graph.Model.Phase;
    public AudioDevice? MicrophoneInUse => _graph.Controller.MicrophoneInUse;
    public IReadOnlyList<AudioDevice> InputDevices => _graph.Controller.InputDevices;
    public bool MicrophoneBlocked => _graph.Controller.MicrophoneBlocked;
    public int CompletedDictations => _graph.Controller.CompletedDictations;
    public StartAtLogin StartAtLogin => StartAtLogin.Off;
    public event Action? StatusChanged;
    public event Action<int, string>? Pasted;
    public void SetHotkey(Shortcut shortcut) => _graph.Controller.SetHotkey(shortcut);
    public void PauseHotkey(bool paused) => _graph.Controller.PauseHotkey(paused);
    public void BeginShortcutCapture(Action<CaptureOutcome> outcome) { }
    public void EndShortcutCapture() { }
    public void SetMicrophone(string? id, string? name) => _graph.Controller.SetMicrophone(id, name);
    public void SetStartAtLogin(bool on) { }
    public void RetryModel() => _graph.Model.Load();
    public void OpenPrivacySettings() => _graph.Controller.RequestMicrophone();
    public void OpenSetup() => _openSetup();
    public void OpenShortcutSettings() => _openShortcutSettings();
    public void CopyText(string text) { }
    public void DictionaryChanged() { }
}
