using Cypher.Core;
using Cypher.Logic.Input;
using Cypher.Logic.Settings;

namespace Cypher.Logic.Views;

/// <summary>
/// The General section. Mac counterpart: <c>GeneralPane.swift</c>. Strings are the Mac's, word
/// for word, except where they name a Mac-only thing (see the comments at each).
/// </summary>
public sealed class GeneralViewModel : Observable
{
    private readonly IWindowBackend _backend;
    private readonly AppSettings _settings;
    private LanguageList? _languages;
    private PopupList? _microphones;

    public GeneralViewModel(IWindowBackend backend, AppSettings settings)
    {
        _backend = backend;
        _settings = settings;
        Recorder = new ShortcutRecorder(backend, () => _settings.Hotkey);
        Recorder.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName == nameof(ShortcutRecorder.Refusal)) Raise(nameof(ShortcutLine), nameof(ShortcutLineIsNotice));
        };
        FinishSetup = new Command(backend.OpenSetup);
        UseRightAlt = new Command(() => SetHotkey(new Shortcut(Vk.RMenu)));
        OpenLanguages = new Command(() => Languages = Languages is null ? new LanguageList(settings, () => Raise(nameof(LanguageSummary), nameof(LanguageLine))) : null);
        OpenMicrophones = new Command(() => Microphones = Microphones is null ? new PopupList(MicrophoneOptions, _settings.MicrophoneId, PickMicrophone) : null);
    }

    // Not ready (GeneralPane.swift:27-34)

    /// <summary>One place that says something is missing and leads to the window that fixes it.</summary>
    public bool ShowsNotReady => _backend.Setup.NeedsWindow;
    public string NotReadyTitle => "Cypher is not ready";
    public string NotReadyDetail => "A setup step is still open.";
    public string FinishSetupTitle => "Finish Setup…";
    public Command FinishSetup { get; }

    // Dictation

    public string DictationLabel => "Dictation";
    public string ShortcutTitle => "Shortcut";
    /// <summary>
    /// The Mac's line plus the hands-free gesture (v1.1). Kept in the shortcut row, where the
    /// key is, instead of a section of its own: it is a way to use the same key.
    /// </summary>
    public const string ShortcutDetail = "Hold the key and speak, let go to paste. Double-tap to keep recording, tap again to stop. Escape cancels.";
    public ShortcutRecorder Recorder { get; }

    /// <summary>The detail line, or in its place the recorder's refusal (same position, brighter).</summary>
    public string ShortcutLine => Recorder.Refusal ?? ShortcutDetail;
    public bool ShortcutLineIsNotice => Recorder.Refusal is not null;

    /// <summary>
    /// Mac: the fn note (GeneralPane.swift:48-51), shown until fn has reached the app once. On
    /// Windows the default is Right Ctrl, which laptops with a Copilot key lack.
    /// </summary>
    public bool ShowsKeyNote => _settings.Hotkey == Shortcut.RightCtrl && !_settings.RightCtrlSeen;
    /// <summary>Mac: "No fn key on this keyboard? Click the shortcut and press another key."</summary>
    public string KeyNote => "No Right Ctrl on this keyboard? Click the shortcut and press another key.";
    /// <summary>Mac: "Use Right Option". Right Alt is on every Windows keyboard.</summary>
    public string UseRightAltTitle => "Use Right Alt";
    public Command UseRightAlt { get; }

    public string LanguagesTitle => "Languages you speak";
    /// <summary>LanguagePicker.swift:28-32: up to two names in full, beyond that the first and a count.</summary>
    public string LanguageSummary => Summary(_settings.Languages);
    public string LanguageLine => _settings.Languages.Count == 1
        ? "Tick every language you dictate in."
        : "Speak any of them. Each dictation is written in the language Cypher hears.";
    public string LanguagesAutomationValue => string.Join(", ", _settings.Languages.Select(l => l.Name()));
    public Command OpenLanguages { get; }

    /// <summary>The open languages list, or null when it is closed. Its order is fixed while it is open.</summary>
    public LanguageList? Languages
    {
        get => _languages;
        set { if (Set(ref _languages, value)) Raise(nameof(LanguagesOpen), nameof(LanguagesClosed)); }
    }

    /// <summary>For the popup's IsOpen: closing it from outside (a click elsewhere, Escape) drops the list.</summary>
    public bool LanguagesOpen
    {
        get => _languages is not null;
        set { if (!value) Languages = null; }
    }

    /// <summary>The face takes no click while its list is open, so the click that closes the list does not reopen it.</summary>
    public bool LanguagesClosed => _languages is null;

    public string FillersTitle => "Remove fillers and repeats";
    public string FillersDetail => "Drops hesitation sounds and accidental repeated words like “I I”. Your phrasing stays as spoken.";
    public bool RemoveFillers
    {
        get => _settings.RemoveFillers;
        set { _settings.RemoveFillers = value; Raise(nameof(RemoveFillers)); }
    }

    public string VerbalFillersTitle => "Remove verbal fillers";
    public string VerbalFillersDetail => "Drops punctuated crutches like “you know”, “I mean” and “, like,”.";
    public bool RemoveVerbalFillers
    {
        get => _settings.RemoveVerbalFillers;
        set { _settings.RemoveVerbalFillers = value; Raise(nameof(RemoveVerbalFillers)); }
    }

    public string LiveTextTitle => "Show text while speaking";
    /// <summary>Says what it costs too: the setting is off by default because the preview decode keeps a core busy during every take.</summary>
    public string LiveTextDetail => "Your words appear above the pill as you talk. Uses extra processor time.";
    public bool LiveText
    {
        get => _settings.LiveText;
        set { _settings.LiveText = value; Raise(nameof(LiveText)); }
    }

    // Sound

    public string SoundLabel => "Sound";
    public string MicrophoneTitle => "Microphone";

    /// <summary>Which microphone is actually used, in one quiet line (GeneralPane.swift:134-139).</summary>
    public string MicrophoneLine => _backend.MicrophoneInUse is { } device ? $"Using {device.Name}."
        : _backend.MicrophoneBlocked ? "Shown once microphone access is allowed." : "No microphone found.";

    /// <summary>
    /// Automatic, then every connected microphone under a rule. A chosen microphone that is
    /// unplugged stays in the list under its own name, marked as not connected (GeneralPane.swift:121-131).
    /// </summary>
    public IReadOnlyList<PopupOption> MicrophoneOptions
    {
        get
        {
            var devices = _backend.InputDevices;
            var options = new List<PopupOption> { new(null, "Automatic") };
            for (int i = 0; i < devices.Count; i++) options.Add(new(devices[i].Id, devices[i].Name, Separated: i == 0));
            if (_settings.MicrophoneId is { } id && devices.All(d => d.Id != id))
            {
                var title = _settings.MicrophoneName is { } name ? $"{name} (not connected)" : "Not connected";
                options.Add(new(id, title, Separated: devices.Count == 0));
            }
            return options;
        }
    }

    public string MicrophoneValue => MicrophoneOptions.FirstOrDefault(o => o.Id == _settings.MicrophoneId)?.Title ?? "";
    public Command OpenMicrophones { get; }

    public PopupList? Microphones
    {
        get => _microphones;
        set { if (Set(ref _microphones, value)) Raise(nameof(MicrophonesOpen), nameof(MicrophonesClosed)); }
    }

    public bool MicrophonesOpen
    {
        get => _microphones is not null;
        set { if (!value) Microphones = null; }
    }

    public bool MicrophonesClosed => _microphones is null;

    /// <summary>Escape in an open list closes it without a change.</summary>
    public Command CloseLists => new(() => { Languages = null; Microphones = null; });

    public string PlaySoundsTitle => "Play sounds";
    public bool PlaySounds
    {
        get => _settings.PlaySounds;
        set { _settings.PlaySounds = value; Raise(nameof(PlaySounds)); }
    }

    // System

    public string SystemLabel => "System";
    public string StartAtLoginTitle => "Open at login";
    public bool StartAtLogin
    {
        get => _backend.StartAtLogin == Views.StartAtLogin.On;
        set { _backend.SetStartAtLogin(value); Raise(nameof(StartAtLogin), nameof(StartAtLoginDetail)); }
    }

    /// <summary>
    /// Windows only. The Mac shows no line here; on Windows the user can switch the entry off in
    /// Task Manager, and the toggle would otherwise read Off with no reason given.
    /// </summary>
    public string? StartAtLoginDetail => _backend.StartAtLogin == Views.StartAtLogin.DisabledInTaskManager
        ? "Turned off in Task Manager. Switch it on here or under Startup apps there." : null;

    /// <summary>Attribution the model's CC BY 4.0 licence asks for. Mac: "... via FluidAudio.", a Mac-only library.</summary>
    public string Attribution => "Speech by NVIDIA Parakeet (CC BY 4.0) via ONNX Runtime.";

    public static string Summary(IReadOnlyList<DictationLanguage> languages) => languages.Count <= 2
        ? string.Join(", ", languages.Select(l => l.Name()))
        : $"{languages[0].Name()} + {languages.Count - 1}";

    /// <summary>Everything may have changed (status event, window shown).</summary>
    public void Refresh()
    {
        // A choice made before the name was stored gets its name the first time it is seen connected.
        if (_settings.MicrophoneId is { } id && _backend.InputDevices.FirstOrDefault(d => d.Id == id) is { } device
            && _settings.MicrophoneName != device.Name)
            _settings.MicrophoneName = device.Name;
        Raise("");
        Recorder.Refresh();
    }

    private void SetHotkey(Shortcut shortcut)
    {
        _backend.SetHotkey(shortcut);
        Raise(nameof(ShowsKeyNote));
        Recorder.Refresh();
    }

    private void PickMicrophone(string? id)
    {
        var name = _backend.InputDevices.FirstOrDefault(d => d.Id == id)?.Name;
        // An unplugged choice that is picked again keeps the name it was stored with.
        if (id is not null && name is null) name = _settings.MicrophoneName;
        _backend.SetMicrophone(id, name);
        Microphones = null;
        Raise(nameof(MicrophoneValue), nameof(MicrophoneOptions), nameof(MicrophoneLine));
    }
}

/// <summary>One choice in a pop-up list (WindowStyle.swift:326-337). <see cref="Separated"/> draws a rule above it.</summary>
public sealed record PopupOption(string? Id, string Title, bool Separated = false);

/// <summary>One row of an open list: a name and a tick, lit by the pointer or the arrow keys (WindowStyle.swift:425-456).</summary>
public sealed record ListRow(object? Key, string Title, bool Ticked, bool Highlighted, bool Separated = false);

/// <summary>
/// The open list of a pop-up button (WindowStyle.swift:372-422). Arrow keys move a highlight
/// (the first press lands on the current choice), Enter or Space picks it, Escape closes it.
/// </summary>
public sealed class PopupList(IReadOnlyList<PopupOption> options, string? selected, Action<string?> pick) : Observable
{
    private int? _highlight;

    public Command StepUp => new(() => Step(-1));
    public Command StepDown => new(() => Step(1));
    public Command PickHighlightedCommand => new(() => PickHighlighted());
    public Command<ListRow> PickRow => new(Pick);
    public string AutomationName => "Microphone";

    public IReadOnlyList<ListRow> Rows => options.Select((o, i) => new ListRow(o.Id, o.Title, o.Id == selected, i == _highlight, o.Separated)).ToList();

    public void Step(int by)
    {
        int current = options.ToList().FindIndex(o => o.Id == selected);
        _highlight = _highlight is { } h ? Math.Clamp(h + by, 0, options.Count - 1) : current >= 0 ? current : 0;
        Raise(nameof(Rows));
    }

    /// <summary>Enter or Space: picks the highlighted row; does nothing before an arrow key lit one.</summary>
    public bool PickHighlighted()
    {
        if (_highlight is not { } h) return false;
        pick(options[h].Id);
        return true;
    }

    public void Pick(ListRow row) => pick((string?)row.Key);
}

/// <summary>
/// The open languages list (LanguagePicker.swift:37-129): every language with a tick, the chosen
/// ones first, and a field that narrows it. The keyboard stays in the field: arrows move the
/// highlight, Enter ticks it.
/// </summary>
public sealed class LanguageList : Observable
{
    private readonly AppSettings _settings;
    private readonly Action _changed;
    /// <summary>Fixed when the list opens, so rows do not jump under the pointer while they are ticked.</summary>
    private readonly IReadOnlyList<DictationLanguage> _order;
    private string _query = "";
    private DictationLanguage? _highlight;

    public LanguageList(AppSettings settings, Action changed)
    {
        _settings = settings;
        _changed = changed;
        var chosen = settings.Languages;
        _order = [.. DictationLanguages.PickerOrder.Where(chosen.Contains),
                  .. DictationLanguages.PickerOrder.Where(l => !chosen.Contains(l)).OrderBy(l => l.Name(), StringComparer.Ordinal)];
    }

    public string Placeholder => "Search";
    public string NothingFound => "No language found";
    public string AutomationName => "Languages you speak";
    public Command StepUp => new(() => Step(-1));
    public Command StepDown => new(() => Step(1));
    public Command SubmitCommand => new(Submit);
    public Command<ListRow> ToggleRow => new(Toggle);

    public string Query
    {
        get => _query;
        set
        {
            if (!Set(ref _query, value)) return;
            // A narrowed list puts the highlight on its best match, so Enter ticks what was typed.
            var shown = Shown;
            _highlight = value.Length == 0 || shown.Count == 0 ? null : shown[0];
            Raise(nameof(Rows), nameof(ShowsNothingFound), nameof(Highlight));
        }
    }

    private List<DictationLanguage> Shown => _order.Where(l => _query.Length == 0 || l.Name().Contains(_query, StringComparison.OrdinalIgnoreCase)).ToList();

    public IReadOnlyList<ListRow> Rows => Shown.Select(l => new ListRow(l, l.Name(), _settings.Languages.Contains(l), l == _highlight)).ToList();
    public bool ShowsNothingFound => Shown.Count == 0;

    /// <summary>The highlighted language, for scrolling it into view.</summary>
    public DictationLanguage? Highlight => _highlight;

    public void Step(int by)
    {
        var shown = Shown;
        if (shown.Count == 0) return;
        _highlight = _highlight is { } h && shown.IndexOf(h) is var index and >= 0
            ? shown[Math.Clamp(index + by, 0, shown.Count - 1)]
            : by > 0 ? shown[0] : shown[^1];
        Raise(nameof(Rows), nameof(Highlight));
    }

    public void Submit()
    {
        if (_highlight is { } h) Toggle(h);
    }

    public void Toggle(ListRow row) => Toggle((DictationLanguage)row.Key!);

    /// <summary>Ticks a language on or off; the last one cannot be unticked (LanguagePicker.swift:121-128).</summary>
    public void Toggle(DictationLanguage language)
    {
        var selection = _settings.Languages;
        var rest = selection.Where(l => l != language).ToList();
        if (rest.Count == selection.Count) _settings.Languages = LanguageSelection.Ordered([.. rest, language]);
        else if (rest.Count > 0) _settings.Languages = rest;
        else return;
        Raise(nameof(Rows));
        _changed();
    }
}

/// <summary>
/// The shortcut as keycaps; click it, then press a key (HotkeyRecorder.swift:7-103). The keys
/// are read from the global hook (<see cref="IWindowBackend.BeginShortcutCapture"/>), which
/// tells Left and Right keys apart. Escape cancels; a refused key says why and keeps listening.
/// </summary>
public sealed class ShortcutRecorder : Observable
{
    private readonly IWindowBackend _backend;
    private readonly Func<Shortcut> _shortcut;
    private bool _listening;
    private string? _refusal;

    public ShortcutRecorder(IWindowBackend backend, Func<Shortcut> shortcut)
    {
        _backend = backend;
        _shortcut = shortcut;
        Toggle = new Command(() => { if (_listening) Stop(); else Start(); });
    }

    public Command Toggle { get; }

    /// <summary>Raised with a line a screen reader should read out (the refusal).</summary>
    public event Action<string>? Announcement;

    public bool IsListening
    {
        get => _listening;
        private set => Set(ref _listening, value);
    }

    /// <summary>Why the last key was turned down; null once a key is accepted or listening stops.</summary>
    public string? Refusal
    {
        get => _refusal;
        private set => Set(ref _refusal, value);
    }

    public IReadOnlyList<string> Keycaps => _shortcut().Keycaps;
    public string Prompt => "Press a key";
    public string AutomationName => $"Shortcut: {_shortcut().Name}";
    public string AutomationHelp => "Click, then press a new shortcut";

    public void Start()
    {
        IsListening = true;
        Refusal = null;
        _backend.PauseHotkey(true);
        _backend.BeginShortcutCapture(Handle);
    }

    /// <summary>Stops listening, also when the window loses focus: the hook is global, and a forgotten recorder would leave dictation paused.</summary>
    public void Stop()
    {
        if (!_listening) return;
        _backend.EndShortcutCapture();
        _backend.PauseHotkey(false);
        Refusal = null;
        IsListening = false;
    }

    public void Refresh() => Raise(nameof(Keycaps), nameof(AutomationName));

    private void Handle(CaptureOutcome outcome)
    {
        if (!_listening) return;
        switch (outcome)
        {
            case CaptureOutcome.Accepted accepted:
                _backend.SetHotkey(accepted.Shortcut);
                Stop();
                Refresh();
                break;
            case CaptureOutcome.Refused refused:
                Refusal = refused.Reason;
                Announcement?.Invoke(refused.Reason);
                break;
            default:
                Stop();
                break;
        }
    }
}
