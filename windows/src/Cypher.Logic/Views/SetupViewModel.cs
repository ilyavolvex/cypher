using Cypher.Logic.Flow;
using Cypher.Logic.Input;
using Cypher.Logic.Interfaces;
using Cypher.Logic.Settings;

namespace Cypher.Logic.Views;

/// <summary>
/// The first-run window. Mac counterpart: <c>SetupView.swift</c>. Two stages in one window of
/// fixed size, so nothing jumps: every step with its state and one action, then, once all are
/// done, a field to try a dictation. The window never closes by itself; only Done or its close
/// button does that, so the user is never left wondering whether setup finished.
/// </summary>
public sealed class SetupViewModel : Observable
{
    private readonly IWindowBackend _backend;
    private readonly AppSettings _settings;
    private readonly IClock _clock;
    private readonly TryStage _try;
    private string _tryText = "";
    private bool _tryShown;
    /// <summary>The shortcut went down since the try stage opened or the key last changed.</summary>
    private bool _keySeen;
    /// <summary>No press for <see cref="KeyPromptAfter"/>: the key may not exist on this keyboard.</summary>
    private bool _keyUnseen;
    /// <summary>Counts restarts of the wait, so an older wait that finishes late does nothing.</summary>
    private int _wait;
    private Shortcut _hotkey;

    /// <summary>
    /// How long the try stage waits for a press before it offers another key. Windows cannot say
    /// which keys a keyboard has (a Surface with a Nordic layout has no Right Ctrl at all), so
    /// silence is the only sign; 8 seconds is long enough to read the line above and try once.
    /// </summary>
    public static readonly TimeSpan KeyPromptAfter = TimeSpan.FromSeconds(8);

    public SetupViewModel(IWindowBackend backend, AppSettings settings, IClock clock)
    {
        _backend = backend;
        _settings = settings;
        _clock = clock;
        _hotkey = settings.Hotkey;
        _try = new TryStage(clock, () => settings.Hotkey, () => settings.RightCtrlSeen);
        _try.Changed += () => Raise(nameof(Footer), nameof(FooterLink), nameof(ShowsKeyPrompt));
        Done = new Command(() => CloseRequested?.Invoke());
        // The same recorder as Settings, in place: the user who has no Right Ctrl changes the key
        // right where they found out, without a trip to another window.
        Recorder = new ShortcutRecorder(backend, () => settings.Hotkey);
        Recorder.PropertyChanged += (_, _) => RecorderChanged();
        ChangeShortcut = Recorder.Toggle;
        backend.StatusChanged += Refresh;
        backend.Pasted += (count, text) =>
        {
            KeySeen();
            _try.Pasted(count, text);
        };
        backend.ShortcutPressed += KeySeen;
        Refresh();
    }

    /// <summary>Done was pressed: the window closes.</summary>
    public event Action? CloseRequested;

    /// <summary>Window title for the taskbar and screen readers; not drawn (SetupView.swift:565).</summary>
    public string WindowTitle => "Cypher Setup";
    public string AppName => "Cypher";

    /// <summary>Every step is done: the try stage shows.</summary>
    public bool IsComplete => _backend.Setup.IsComplete;

    // Stage 1, the steps (SetupView.swift:113-248)

    public string StepsTitle => SetupCheck.Title;
    public string ProgressLine => _backend.Setup.ProgressLine;
    public string PrivacyLine => SetupCheck.PrivacyLine;

    public IReadOnlyList<SetupStepRow> Steps
    {
        get
        {
            var setup = _backend.Setup;
            var prominent = setup.ProminentStep;
            return setup.Steps.Select((step, i) => new SetupStepRow(i + 1, SetupCheck.RowFor(step), i == prominent,
                step is SetupCheck.Step.SpeechModel { Status: SetupCheck.ModelStatus.Loading }, RunAction)).ToList();
        }
    }

    private void RunAction(SetupCheck.RowAction action)
    {
        if (action == SetupCheck.RowAction.OpenPrivacySettings) _backend.OpenPrivacySettings();
        else if (action == SetupCheck.RowAction.TryAgain) _backend.RetryModel();
    }

    // Stage 2, try it (SetupView.swift:252-347)

    public IReadOnlyList<string> Keycaps => _settings.Hotkey.Keycaps;

    /// <summary>The large keycap and "Change Shortcut…" both start this recorder.</summary>
    public ShortcutRecorder Recorder { get; }
    public string KeycapAutomationName => $"Shortcut: {_settings.Hotkey.Name}. Click to change it.";

    /// <summary>The try stage has waited long enough without a press: offer another key, more visibly.</summary>
    public bool ShowsKeyPrompt => _keyUnseen && !_keySeen && !Recorder.IsListening && !_try.Dictated;
    public string TryTitle => TryStage.Heading;
    public string TryLine => _try.Line;
    public string Placeholder => TryStage.Placeholder;

    public string TryText
    {
        get => _tryText;
        set
        {
            if (!Set(ref _tryText, value)) return;
            Raise(nameof(ShowsPlaceholder));
            _try.FieldChanged(value);
        }
    }

    public bool ShowsPlaceholder => _tryText.Length == 0;
    /// <summary>
    /// One quiet line under the field: empty at first, then a hint, where to click, or the closing
    /// words. While the recorder listens it says what to do, or why a key was turned down. When
    /// the key prompt shows, this is its lead and <see cref="FooterLink"/> its clickable part.
    /// </summary>
    public string Footer =>
        Recorder.IsListening ? Recorder.Refusal ?? "Press the key you want. Escape cancels."
        : ShowsKeyPrompt ? (_settings.Hotkey == Shortcut.RightCtrl ? "No Right Ctrl on your keyboard?" : "Nothing happening?")
        // TryStage's own 20 second "No Right Ctrl?" hint is replaced by the key prompt, which comes
        // sooner and leads straight to the recorder.
        : _try.KeyHint && !_try.Dictated && !_try.MissedField ? "" : _try.Footer;

    /// <summary>The clickable end of the key prompt, empty otherwise. Starts the recorder.</summary>
    public string FooterLink => ShowsKeyPrompt ? "Click here and press the key you want." : "";

    /// <summary>A refused key: the line is brighter, as the refusal in Settings.</summary>
    public bool FooterIsNotice => Recorder.IsListening && Recorder.Refusal is not null;
    public string ChangeShortcutTitle => TryStage.ChangeShortcut;
    public string DoneTitle => TryStage.Done;
    public Command ChangeShortcut { get; }
    public Command Done { get; }

    public void Refresh()
    {
        // The try stage starts counting dictations when it first comes up, as the Mac's onAppear.
        if (IsComplete && !_tryShown)
        {
            _tryShown = true;
            _try.Appeared(_backend.CompletedDictations);
            _ = WaitForKey();
        }
        Raise("");
    }

    /// <summary>The window lost the keyboard: the global recorder must not keep listening (as Settings does).</summary>
    public void Deactivated() => Recorder.Stop();

    private void KeySeen()
    {
        if (_keySeen) return;
        _keySeen = true;
        _keyUnseen = false;
        Raise(nameof(ShowsKeyPrompt), nameof(Footer), nameof(FooterLink));
    }

    private void RecorderChanged()
    {
        // A new key starts the wait again: it is a fresh question whether this one works.
        if (_settings.Hotkey != _hotkey)
        {
            _hotkey = _settings.Hotkey;
            _keySeen = false;
            _keyUnseen = false;
            _ = WaitForKey();
        }
        Raise(nameof(Keycaps), nameof(TryLine), nameof(KeycapAutomationName), nameof(ShowsKeyPrompt),
              nameof(Footer), nameof(FooterLink), nameof(FooterIsNotice));
    }

    private async Task WaitForKey()
    {
        int wait = ++_wait;
        await _clock.Delay(KeyPromptAfter);
        if (wait != _wait || _keySeen) return;
        _keyUnseen = true;
        Raise(nameof(ShowsKeyPrompt), nameof(Footer), nameof(FooterLink));
    }
}

/// <summary>
/// One step: its number (a tick once done), what it is, one line about it, its one action on
/// the right, and a progress bar under the line while the model downloads (SetupView.swift:354-410).
/// </summary>
public sealed class SetupStepRow
{
    internal SetupStepRow(int number, SetupCheck.Row row, bool prominent, bool spinner, Action<SetupCheck.RowAction> run)
    {
        Number = number;
        Title = row.Title;
        Detail = row.Detail;
        Done = row.Done;
        Prominent = prominent;
        ShowsSpinner = spinner;
        Fraction = row.Progress;
        ActionTitle = SetupCheck.ActionTitle(row.Action);
        Action = new Command(() => run(row.Action));
        ShowsAction = row.Action != SetupCheck.RowAction.None;
    }

    public int Number { get; }
    public string NumberText => Number.ToString(System.Globalization.CultureInfo.InvariantCulture);
    public string Title { get; }
    public string Detail { get; }
    public bool Done { get; }
    public bool NotDone => !Done;
    /// <summary>The card's first row has no rule above it.</summary>
    public bool IsFirst => Number == 1;
    /// <summary>The first step that waits for the user gets the bright button: one obvious next thing.</summary>
    public bool Prominent { get; }
    public bool ShowsSpinner { get; }
    public double? Fraction { get; }
    public bool ShowsBar => Fraction is not null;
    public double BarFraction => Fraction ?? 0;
    public bool ShowsAction { get; }
    public string ActionTitle { get; }
    public Command Action { get; }
    public string AutomationName => $"Step {Number}, {Title}. {(Done ? "Done." : Detail)}";
}
