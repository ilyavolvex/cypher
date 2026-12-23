using Cypher.Core;
using Cypher.Logic.Flow;
using Cypher.Logic.Input;
using Cypher.Logic.Interfaces;
using Cypher.Logic.Model;
using Cypher.Logic.Settings;
using Cypher.Logic.Views;
using SkiaSharp;
using WindowPreview;

// Draws every screen of the Settings and first-run windows from the view models and
// WindowMetrics, and measures the result against the Mac app's approved screenshots.
//
//   dotnet run -- <output folder> [<folder with the Mac reference screenshots>]
//
// Writes one PNG per screen at 2x (the Mac references' scale), the General pane at its minimum
// size and at 150 percent, a 500 row History, and prints the structural lines (card edges,
// rules, row dividers, title ink) of each screen next to the Mac's, with the difference in points.

System.Globalization.CultureInfo.DefaultThreadCurrentCulture = System.Globalization.CultureInfo.InvariantCulture;
System.Globalization.CultureInfo.CurrentCulture = System.Globalization.CultureInfo.InvariantCulture;
// The real model's size, so the previews show the number the app shows.
var modelBytes = ModelManifest.ParakeetInt8.TotalBytes;
var output = args.Length > 0 ? args[0] : "window-preview";
var handoff = args.Length > 1 ? args[1] : null;
Directory.CreateDirectory(output);
var data = Path.Combine(Path.GetTempPath(), "cypher-window-preview-" + Guid.NewGuid().ToString("N"));
Directory.CreateDirectory(data);

try
{
    var clock = new StillClock(new DateTimeOffset(2026, 12, 4, 17, 30, 0, TimeSpan.Zero));
    var backend = new PreviewBackend();
    var settings = new AppSettings(Path.Combine(data, "settings.json"), ["en-US", "ru-RU"], []);
    backend.Settings = settings;
    var history = new HistoryStore(Path.Combine(data, "history.json"));
    var dictionary = new DictionaryStore(Path.Combine(data, "dictionary.json"));
    var vm = new SettingsViewModel(backend, settings, dictionary, history, clock, "Version 1.0", "HH.mm", TimeZoneInfo.Utc);

    var shots = new List<(string Name, string? Mac, SKBitmap Mine)>();

    // General: not ready while the model downloads, the Right Ctrl note showing (the Mac's fn note).
    backend.Phase = new ModelPhase.Downloading(new DownloadProgress(modelBytes * 87 / 100, modelBytes, 1));
    backend.Raise();
    vm.Pane = Pane.General;
    shots.Add(("general", "window-v3/window-general.png", Window(vm, Grid.DefaultWidth, Grid.DefaultHeight, 2)));
    shots.Add(("general-minimum", "window-v3/window-general-minimum.png", Window(vm, Grid.MinimumWidth, Grid.MinimumHeight, 2)));
    shots.Add(("general-150", null, Window(vm, Grid.DefaultWidth, Grid.DefaultHeight, 1.5)));
    // v1.1: the Dictation card with the live text switch on, the hands-free line in the shortcut row.
    backend.Phase = new ModelPhase.Ready();
    backend.Raise();
    vm.General.LiveText = true;
    shots.Add(("general-live-text", null, Window(vm, Grid.DefaultWidth, Grid.DefaultHeight, 2)));
    shots.Add(("general-live-text-minimum", null, Window(vm, Grid.MinimumWidth, Grid.MinimumHeight, 2)));
    vm.General.LiveText = false;
    backend.Phase = new ModelPhase.Failed(DownloadFailure.NoInternet, "");
    backend.Raise();
    shots.Add(("general-failed", "window-v3/window-general-failed.png", Window(vm, Grid.DefaultWidth, Grid.DefaultHeight, 2)));
    backend.Phase = new ModelPhase.Ready();
    backend.Raise();

    vm.Pane = Pane.Dictionary;
    shots.Add(("dictionary-empty", "window-v3/window-dictionary-empty.png", Window(vm, Grid.DefaultWidth, Grid.DefaultHeight, 2)));
    // The Mac screenshot's words, newest first as the list shows them.
    foreach (var (written, heard) in new[] { ("Acme Labs", "acme"), ("Kubernetes", "cooper netties"), ("Parakeet", ""), ("FluidAudio", "fluid audio"),
                                            ("PostgreSQL", "postgres sequel"), ("macOS", ""), ("GitHub", "git hub"), ("SwiftUI", "swift you eye") })
    {
        vm.Dictionary.NewWritten = written;
        vm.Dictionary.NewHeard = heard;
        vm.Dictionary.Add.Execute(null);
    }
    shots.Add(("dictionary", "window-v3/window-dictionary.png", Window(vm, Grid.DefaultWidth, Grid.DefaultHeight, 2)));
    shots.Add(("dictionary-russian", null, WithRussianWords(vm, dictionary)));

    vm.Pane = Pane.History;
    shots.Add(("history-empty", "window-v3/window-history-empty.png", Window(vm, Grid.DefaultWidth, Grid.DefaultHeight, 2)));
    var today = new DateTimeOffset(2026, 12, 4, 0, 0, 0, TimeSpan.Zero);
    foreach (var (day, time, text) in new[]
    {
        (-1, "10:16", "Remind me to send the invoice to the new client on Monday."),
        (-1, "12:40", "The render finished in eleven minutes, which is twice as fast as the old setup."),
        (-1, "15:04", "Add a note to the changelog: the menu bar icon now follows the system appearance."),
        (0, "12:28", "Can you move the review call to Thursday afternoon? Friday does not work for me."),
        (0, "14:28", "Thanks for the notes. I will fix the intro and send the next cut tonight."),
        (0, "15:28", "Open the pull request, check that the tests pass, and merge it if nothing else changed."),
        (0, "16:57", "Let's keep the pill small and quiet. No glow, no colour, just seven bars that follow my voice, and a short click when it starts and when it stops so I never have to look at the screen to know that it is listening."),
        (0, "17:24", "Just upload both versions, please."),
    })
    {
        history.Add(text, today.AddDays(day).Add(TimeSpan.Parse(time, System.Globalization.CultureInfo.InvariantCulture)));
    }
    vm.History.Reload();
    shots.Add(("history", "window-v3/window-history.png", Window(vm, Grid.DefaultWidth, Grid.DefaultHeight, 2)));
    vm.History.Query = "zebra";
    shots.Add(("history-no-results", "window-v3/window-history-no-results.png", Window(vm, Grid.DefaultWidth, Grid.DefaultHeight, 2)));
    vm.History.Query = "";
    // Many dictations and a long Russian one, in a store of their own so the order is the app's
    // (the store keeps the newest first, as dictations arrive).
    var many = new HistoryStore(Path.Combine(data, "history-500.json"));
    for (int i = 0; i < 500; i++) many.Add($"Dictation number {i + 1}, a line long enough to show how the rows sit when there are many of them.", today.AddDays(-5 + i / 100).AddMinutes(i));
    many.Add("Привет, это проверка диктовки на русском языке. Текст должен переноситься по словам и обрезаться после четырёх строк, а под ним должна появиться ссылка «Show all», потому что строк больше, чем помещается в свёрнутую строку истории. Ещё одно предложение, чтобы точно вышло больше четырёх строк текста в этой строке.", today.AddHours(17.6));
    var vmMany = new SettingsViewModel(backend, settings, dictionary, many, clock, "Version 1.0", "HH.mm", TimeZoneInfo.Utc) { Pane = Pane.History };
    shots.Add(("history-500", null, Window(vmMany, Grid.DefaultWidth, Grid.DefaultHeight, 2)));
    many.WaitForWrites();

    vm.Pane = Pane.Pro;
    shots.Add(("pro", "window-v3/pro.png", Window(vm, Grid.DefaultWidth, Grid.DefaultHeight, 2)));

    // First run.
    var setup = new SetupViewModel(backend, settings, clock);
    void Step(string name, string? mac, bool blocked, ModelPhase phase, bool offline = false)
    {
        backend.Blocked = blocked;
        backend.Phase = phase;
        backend.Offline = offline;
        backend.Raise();
        shots.Add((name, mac, SetupShot(setup)));
    }
    Step("setup-first-launch", "polish-v1/setup-01-first-launch.png", false, new ModelPhase.Downloading(new DownloadProgress(0, modelBytes, 0)));
    Step("setup-microphone-off", "polish-v1/setup-02-microphone-denied.png", true, new ModelPhase.Downloading(new DownloadProgress(modelBytes / 9, modelBytes, 1)));
    Step("setup-downloading", "polish-v1/setup-07-downloading.png", false, new ModelPhase.Downloading(new DownloadProgress(modelBytes * 87 / 100, modelBytes, 1)));
    Step("setup-loading", "polish-v1/setup-08-loading.png", false, new ModelPhase.Loading());
    Step("setup-download-failed", "polish-v1/setup-09-download-failed.png", false, new ModelPhase.Failed(DownloadFailure.DiskFull, ""));
    Step("setup-download-offline", "polish-v1/setup-10-download-offline.png", false, new ModelPhase.Failed(DownloadFailure.NoInternet, ""), offline: true);
    Step("setup-try", "polish-v1/setup-11-try-it.png", false, new ModelPhase.Ready());
    // v1.1: eight seconds with no press of the shortcut, then the recorder started from the link,
    // a refused key, and the Menu key taken.
    clock.Advance(SetupViewModel.KeyPromptAfter.TotalSeconds);
    shots.Add(("setup-try-no-key-seen", "polish-v1/setup-12-try-it-no-fn.png", SetupShot(setup)));
    setup.Recorder.Toggle.Execute(null);
    shots.Add(("setup-try-listening", null, SetupShot(setup)));
    backend.Capture?.Invoke(new CaptureOutcome.Refused(ShortcutRules.Refusal('A', ShortcutModifiers.None)!));
    shots.Add(("setup-try-refused", null, SetupShot(setup)));
    backend.Capture?.Invoke(new CaptureOutcome.Accepted(new Shortcut(0x5D)));
    shots.Add(("setup-try-menu-key", null, SetupShot(setup)));
    backend.SetHotkey(Shortcut.RightCtrl);
    setup.Refresh();
    setup.TryText = "Testing one two three.";
    backend.Paste("Testing one two three.");
    clock.Advance(2);
    shots.Add(("setup-done", "polish-v1/setup-13-done.png", SetupShot(setup)));

    foreach (var (name, mac, mine) in shots)
    {
        var path = Path.Combine(output, name + ".png");
        using (var file = File.Create(path)) mine.Encode(file, SKEncodedImageFormat.Png, 100);
        Console.WriteLine(path);
        if (handoff is not null && mac is not null && File.Exists(Path.Combine(handoff, mac)))
        {
            using var reference = SKBitmap.Decode(Path.Combine(handoff, mac));
            Console.WriteLine(Measure.Report(name, mac, reference, mine));
        }
        mine.Dispose();
    }
    Console.WriteLine($"Text face used for the preview: {Painter.FaceName} (Segoe UI is not on this Mac).");
    history.WaitForWrites();
}
finally
{
    Directory.Delete(data, recursive: true);
}
return;

static SKBitmap Window(SettingsViewModel vm, double w, double h, double scale)
{
    var bitmap = new SKBitmap((int)Math.Round(w * scale), (int)Math.Round(h * scale));
    using var canvas = new SKCanvas(bitmap);
    canvas.Scale((float)scale);
    Screens.Settings(new Painter(canvas), vm, w, h);
    return bitmap;
}

static SKBitmap SetupShot(SetupViewModel vm)
{
    var bitmap = new SKBitmap((int)(SetupMetrics.Width * 2), (int)(SetupMetrics.Height * 2));
    using var canvas = new SKCanvas(bitmap);
    canvas.Scale(2);
    Screens.Setup(new Painter(canvas), vm);
    return bitmap;
}

static SKBitmap WithRussianWords(SettingsViewModel vm, DictionaryStore dictionary)
{
    vm.Dictionary.NewWritten = "Тинькофф";
    vm.Dictionary.NewHeard = "тиньков";
    vm.Dictionary.Add.Execute(null);
    vm.Dictionary.NewWritten = "An exceptionally long product name that runs past its column";
    vm.Dictionary.NewHeard = "a very long heard as phrase that is cut at the column edge";
    vm.Dictionary.Add.Execute(null);
    var shot = Window(vm, Grid.MinimumWidth, Grid.MinimumHeight, 2);
    _ = dictionary;
    return shot;
}

/// <summary>A clock that stands still until moved; delays never finish on their own.</summary>
internal sealed class StillClock(DateTimeOffset wall) : IClock
{
    private readonly List<(double Due, TaskCompletionSource Done)> _waiters = [];
    public double Now { get; private set; }
    public DateTimeOffset WallNow => wall.AddSeconds(Now);

    public Task Delay(TimeSpan delay, CancellationToken cancellation = default)
    {
        var done = new TaskCompletionSource();
        cancellation.Register(() => done.TrySetCanceled(cancellation));
        _waiters.Add((Now + delay.TotalSeconds, done));
        return done.Task;
    }

    public void Advance(double seconds)
    {
        Now += seconds;
        foreach (var w in _waiters.Where(w => w.Due <= Now).ToList()) { _waiters.Remove(w); w.Done.TrySetResult(); }
    }
}

/// <summary>The running app as the windows see it, set by hand for each screen.</summary>
internal sealed class PreviewBackend : IWindowBackend
{
    public bool Blocked, Offline;
    public ModelPhase Phase = new ModelPhase.Ready();
    public AppSettings? Settings;
    private int _completed;

    public SetupCheck Setup => SetupCheck.From(Blocked, Phase, Offline, ModelManifest.ParakeetInt8.TotalBytes);
    public ModelPhase ModelPhase => Phase;
    public AudioDevice? MicrophoneInUse => new("mic-1", "Microphone (Realtek(R) Audio)");
    public IReadOnlyList<AudioDevice> InputDevices => [new("mic-1", "Microphone (Realtek(R) Audio)")];
    public bool MicrophoneBlocked => Blocked;
    public int CompletedDictations => _completed;
    public StartAtLogin StartAtLogin => StartAtLogin.Off;

    public event Action? StatusChanged;
    public event Action<int, string>? Pasted;
    public event Action? ShortcutPressed;

    public void Raise() => StatusChanged?.Invoke();
    public void PressShortcut() => ShortcutPressed?.Invoke();
    public void Paste(string text) => Pasted?.Invoke(++_completed, text);

    public void SetHotkey(Shortcut shortcut) { if (Settings is not null) Settings.Hotkey = shortcut; }
    public void PauseHotkey(bool paused) { }
    public Action<CaptureOutcome>? Capture;
    public void BeginShortcutCapture(Action<CaptureOutcome> outcome) => Capture = outcome;
    public void EndShortcutCapture() { }
    public void SetMicrophone(string? id, string? name) { }
    public void SetStartAtLogin(bool on) { }
    public void RetryModel() { }
    public void OpenPrivacySettings() { }
    public void OpenSetup() { }
    public void OpenShortcutSettings() { }
    public void CopyText(string text) { }
    public void DictionaryChanged() { }
}
