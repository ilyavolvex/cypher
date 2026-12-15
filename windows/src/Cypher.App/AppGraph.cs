using Cypher.Core;
using Cypher.Logic.Diagnostics;
using Cypher.Logic.Flow;
using Cypher.Logic.Input;
using Cypher.Logic.Interfaces;
using Cypher.Logic.Language;
using Cypher.Logic.Model;
using Cypher.Logic.Paste;
using Cypher.Logic.Settings;
using Cypher.Logic.Shell;

namespace Cypher.App;

/// <summary>
/// The Windows-only leaves of the app, made by the platform. The real one is
/// <c>Cypher.Win.WinPlatform</c>, a short list of constructor calls; tests pass fakes. Every
/// factory is called once, by <see cref="AppGraph.Build"/>, on the controller's thread, in the
/// order they are listed here.
/// </summary>
public interface IPlatform
{
    IClock Clock { get; }
    DataLocations Data { get; }
    /// <summary>The folder with the shipped <c>&lt;code&gt;.words.gz</c> lists (<c>Language</c> beside Cypher.exe).</summary>
    string LanguageFolder { get; }
    /// <summary>The user's languages (BCP 47), to seed the first language selection.</summary>
    IReadOnlyList<string> UserLanguages { get; }
    ModelManifest Manifest { get; }
    HttpClient Http { get; }

    ITranscriber Transcriber(RealWords words, Func<IReadOnlyList<DictationLanguage>> selection);
    IToast Toast();
    IHotkeySource Hotkeys(Shortcut shortcut);
    IRecorder Recorder();
    IPaster Paster();
    IContextProbe Probe();
    IPill Pill();
    ISounds? Sounds();
    /// <summary>
    /// The live text view for takes with the live text setting on; null where there is none. The
    /// default keeps platforms written before live text (test fakes) compiling unchanged.
    /// </summary>
    ILiveText? LiveText() => null;
}

/// <summary>
/// Every long-lived object of the app, built in one place from a platform. The real
/// <c>Program</c> and the graph test both call <see cref="Build"/>, so the order of construction
/// the app runs with is the one the test drives.
/// </summary>
public sealed class AppGraph
{
    public required IClock Clock { get; init; }
    public required DataLocations Data { get; init; }
    public required AppSettings Settings { get; init; }
    public required HistoryStore History { get; init; }
    public required DictionaryStore Dictionary { get; init; }
    public required TimingLog Log { get; init; }
    public required RealWords Words { get; init; }
    public required ITranscriber Transcriber { get; init; }
    public required IToast Toast { get; init; }
    public required ModelLoader Model { get; init; }
    public required IHotkeySource Hotkeys { get; init; }
    public required IRecorder Recorder { get; init; }
    public required DictationController Controller { get; init; }

    /// <summary>Builds the graph. Call on the controller's thread (the WPF dispatcher thread in the app).</summary>
    public static AppGraph Build(IPlatform platform)
    {
        var data = platform.Data;
        // The stores create their folder on first write, the timing log and the downloader do
        // not; made here so no first write anywhere depends on another having happened.
        Directory.CreateDirectory(data.RoamingFolder);
        Directory.CreateDirectory(data.LocalFolder);
        var clock = platform.Clock;
        var settings = new AppSettings(data.Settings, platform.UserLanguages, []);
        var history = new HistoryStore(data.History);
        var dictionary = new DictionaryStore(data.Dictionary);
        var log = new TimingLog(data.TimingLog, settings.TimingLog, clock);
        var words = new RealWords(platform.LanguageFolder);
        var transcriber = platform.Transcriber(words, () => settings.Languages);
        var toast = platform.Toast();
        var model = new ModelLoader(new ModelDownloader(platform.Http), platform.Manifest,
                                    data.ModelFolder(platform.Manifest.Name), transcriber, toast);
        var hotkeys = platform.Hotkeys(settings.Hotkey);
        var recorder = platform.Recorder();
        var controller = new DictationController(settings, history, dictionary, hotkeys, recorder, platform.Paster(), new PasteMemory(),
                                                 platform.Probe(), platform.Pill(), platform.Sounds(), toast, clock, transcriber,
                                                 model, log, new NameTagger(words), platform.LiveText());
        return new AppGraph
        {
            Clock = clock, Data = data, Settings = settings, History = history, Dictionary = dictionary, Log = log, Words = words,
            Transcriber = transcriber, Toast = toast, Model = model, Hotkeys = hotkeys, Recorder = recorder, Controller = controller,
        };
    }

    /// <summary>A returning launch is inside its settle time (set by <c>AppShell</c>): the tray holds back "setup needed".</summary>
    public bool SetupSettling { get; set; }

    /// <summary>What the tray shows right now.</summary>
    public TrayState TrayState
    {
        get
        {
            var state = TrayState.From(Controller.MicrophoneBlocked, Model.Phase, Model.IsOffline, Model.Manifest.TotalBytes,
                                       Settings.Hotkey, Controller.LastDictation);
            return SetupSettling ? state.Settling() : state;
        }
    }
}
