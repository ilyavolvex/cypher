using System.Diagnostics;
using System.Globalization;
using Cypher.Core;
using Cypher.Logic.Audio;
using Cypher.Logic.Context;
using Cypher.Logic.Diagnostics;
using Cypher.Logic.Input;
using Cypher.Logic.Interfaces;
using Cypher.Logic.Model;
using Cypher.Logic.Paste;
using Cypher.Logic.Settings;

namespace Cypher.Logic.Flow;

/// <summary>
/// The dictation flow: key down records, key up transcribes and pastes. A port of the Mac's
/// <c>AppModel.swift</c>, dictation part, with the same order of operations and the same
/// constants (taken from <see cref="HoldGesture"/>, <see cref="StartGate"/> and <see cref="TakeBuffer"/>).
/// </summary>
/// <remarks>
/// <para>Single-threaded by design, like the Mac's main actor. Every public member is called,
/// and every interface event is raised, on one thread (the WPF dispatcher thread in the app, the
/// test thread in tests), and every await continues on that thread through its synchronization
/// context. No member is safe to call from any other thread, and nothing here locks.</para>
/// <para>The paste memory is the composition root's to feed: it wires the keyboard hook's key
/// downs, mouse clicks and foreground switches to <see cref="PasteMemory"/>.</para>
/// </remarks>
public sealed class DictationController
{
    /// <summary>
    /// The longest recording. At this length the take ends as if the key was released, so a
    /// missed key up cannot keep the microphone open indefinitely.
    /// </summary>
    public static readonly TimeSpan MaxRecording = TimeSpan.FromSeconds(TakeBuffer.MaxDuration);

    /// <summary>An Escape this long into a take says so; a short one goes quietly (Mac: the literal 5).</summary>
    public const double CancelNoticeAfter = 5;

    /// <summary>How often the microphone switches and the hook are looked at (Mac: the 0.5 s poll timer).</summary>
    public static readonly TimeSpan PollInterval = TimeSpan.FromSeconds(0.5);

    /// <summary>How often live text decodes the audio so far at most; slower machines stretch it (<see cref="LivePacing"/>).</summary>
    public static readonly TimeSpan PreviewInterval = TimeSpan.FromSeconds(LivePacing.Interval);

    /// <summary>Upper limit for finishing work when quitting, so quitting can never hang (Mac: 4 s).</summary>
    public static readonly TimeSpan QuitDeadline = TimeSpan.FromSeconds(4);

    /// <summary>
    /// How long the History add waits for a read of the focused field still running. Only a read
    /// that finished can rule out a password field; a later one keeps the dictation out of History.
    /// No Mac counterpart: the Mac keeps a dictation whose read was late (and checks secure input
    /// instead, which Windows does not have).
    /// </summary>
    public static readonly TimeSpan SecureCheckWait = TimeSpan.FromSeconds(1);

    private readonly AppSettings _settings;
    private readonly HistoryStore _history;
    private readonly DictionaryStore _dictionary;
    private readonly IHotkeySource _hotkeys;
    private readonly IRecorder _recorder;
    private readonly IPaster _paster;
    private readonly PasteMemory _pasteMemory;
    private readonly IContextProbe _probe;
    private readonly IPill _pill;
    private readonly ISounds? _sounds;
    private readonly IToast _toast;
    private readonly IClock _clock;
    private readonly ITranscriber _transcriber;
    private readonly ModelLoader _model;
    private readonly TimingLog _log;
    private readonly INameTagger? _names;
    private readonly ILiveText? _liveText;

    private HoldGesture _gesture = new();
    private readonly DoubleTap _doubleTap = new();
    /// <summary>
    /// The current take is locked hands free: it runs with no key held until a clean tap of the
    /// shortcut, Escape, the cap or quitting ends it.
    /// </summary>
    private bool _locked;
    /// <summary>During a locked take: the shortcut is down (a stop tap in progress).</summary>
    private bool _lockPress;
    /// <summary>During a locked take: another key went down while the shortcut was, so this press is a chord, not a stop.</summary>
    private bool _lockChord;
    private readonly StartGate _gate = new();
    /// <summary>Numbers each dictation, so a late "audio is flowing" from an earlier one is ignored.</summary>
    private int _session;
    private double _keyDownAt;
    private double? _announcedAt;
    /// <summary>
    /// The key has been down for <see cref="HoldGesture.AnnounceAfter"/>: this is a dictation, not
    /// a tap or the first key of a chord, so the click and the pill may appear.
    /// </summary>
    private bool _holdConfirmed;
    /// <summary>Counts key presses, so a check that waits for a real hold knows it is still the same press.</summary>
    private int _pressCount;
    /// <summary>
    /// The newest dictation between key up and paste. The next one waits for it before pasting,
    /// so dictations always arrive in the order they were spoken. Completes when that dictation
    /// has pasted or ended without a paste, and never before the one released ahead of it; it
    /// never faults.
    /// </summary>
    private Task? _pasteTail;
    /// <summary>The dictation that was ended by the length cap, to say so after its paste.</summary>
    private int? _cappedDictation;
    /// <summary>The language of the last dictation with text, for the tie break on very short takes.</summary>
    private (DictationLanguage Language, DateTimeOffset At)? _lastLanguage;
    private bool _microphoneBlocked;
    private CancellationTokenSource? _poll;
    /// <summary>The live text of the current take; null when the setting is off or it has not started.</summary>
    private LiveTake? _live;

    /// <summary>
    /// One take's live text: the preview, how much audio it was given, and the counts for the
    /// timing log (ticks with text, skipped ones, their time, and all time spent in ticks).
    /// </summary>
    private sealed class LiveTake(int session, ILivePreview preview, IReadOnlyList<DictationLanguage> languages, double started)
    {
        public readonly int Session = session;
        public readonly ILivePreview Preview = preview;
        public readonly IReadOnlyList<DictationLanguage> Languages = languages;
        public readonly double Started = started;
        public readonly CancellationTokenSource Stop = new();
        public int Read;
        public int Ticks, Skipped;
        public double TickSeconds, LongestTick, BusySeconds;
    }

    public DictationController(AppSettings settings, HistoryStore history, DictionaryStore dictionary,
                               IHotkeySource hotkeys, IRecorder recorder, IPaster paster, PasteMemory pasteMemory,
                               IContextProbe probe, IPill pill, ISounds? sounds, IToast toast, IClock clock,
                               ITranscriber transcriber, ModelLoader model, TimingLog log, INameTagger? names = null,
                               ILiveText? liveText = null)
    {
        _settings = settings;
        _history = history;
        _dictionary = dictionary;
        _hotkeys = hotkeys;
        _recorder = recorder;
        _paster = paster;
        _pasteMemory = pasteMemory;
        _probe = probe;
        _pill = pill;
        _sounds = sounds;
        _toast = toast;
        _clock = clock;
        _transcriber = transcriber;
        _model = model;
        _log = log;
        // The Mac's NLTagger: a dictation that opens with a name keeps its capital mid-sentence.
        _names = names;
        _liveText = liveText;
        hotkeys.Shortcut = settings.Hotkey;
    }

    public bool IsRecording { get; private set; }
    /// <summary>The current take is locked hands free (double-tap).</summary>
    public bool IsLocked => _locked;
    /// <summary>Dictations recorded but not yet pasted. Quitting waits for these.</summary>
    public int PendingDictations { get; private set; }
    /// <summary>Counts dictations that were pasted, so the setup window sees its try-out happen.</summary>
    public int CompletedDictations { get; private set; }
    /// <summary>
    /// The newest pasted dictation as the user reads it (no spaces around it), so the setup
    /// window can tell whether it landed in its own field or somewhere else.
    /// </summary>
    public string? LastPastedText { get; private set; }
    /// <summary>The microphone dictation records from right now, and every input, for General.</summary>
    public AudioDevice? MicrophoneInUse { get; private set; }
    public IReadOnlyList<AudioDevice> InputDevices { get; private set; } = [];
    /// <summary>One of Windows' microphone privacy switches is off (Mac: microphone not authorized).</summary>
    public bool MicrophoneBlocked => _microphoneBlocked;
    public PasteMemory PasteMemory => _pasteMemory;

    /// <summary>Something shown in the tray menu or the setup window changed (Mac: <c>onStatusChange</c>).</summary>
    public event Action? StatusChanged;
    /// <summary>A dictation was pasted; carries <see cref="CompletedDictations"/> and <see cref="LastPastedText"/> (Mac: observation of both).</summary>
    public event Action<int, string>? Pasted;
    /// <summary>Opens the setup window; messages that name a problem setup can fix call it on click.</summary>
    public Action? OpenSetup { get; set; }

    // Launch

    /// <summary>Wires the events, installs the hook, prepares the microphone, starts the model.</summary>
    public void Start()
    {
        _hotkeys.Event += Handle;
        _pill.AudioSource = _recorder.TakeNewAudio;
        _recorder.Flowing += AudioFlowing;
        _recorder.Blocked += MicrophoneWentSilent;
        _recorder.DevicesChanged += DevicesChanged;
        _model.Changed += () => StatusChanged?.Invoke();
        _model.OpenSetup = () => OpenSetup?.Invoke();
        RefreshPermissions();
        // The microphone is prepared (not opened), so a key press only starts it.
        _recorder.Select(_settings.MicrophoneId);
        _poll = new CancellationTokenSource();
        _ = Poll(_poll.Token);
        _model.Load();
    }

    /// <summary>Stops the poll and removes the hook.</summary>
    public void Stop()
    {
        _poll?.Cancel();
        _hotkeys.Stop();
    }

    private async Task Poll(CancellationToken stop)
    {
        // Privacy switches can change in Settings at any time; looking twice a second is cheap
        // (three registry reads) and makes the setup window feel live.
        while (!stop.IsCancellationRequested)
        {
            try { await _clock.Delay(PollInterval, stop); }
            catch (OperationCanceledException) { return; }
            RefreshPermissions();
        }
    }

    /// <summary>What is missing right now, for the setup window and the menu.</summary>
    public SetupCheck Setup => SetupCheck.From(_microphoneBlocked, _model.Phase, _model.IsOffline, _model.Manifest.TotalBytes);

    /// <summary>One line for the tray menu.</summary>
    public string StatusLine => SetupCheck.StatusLine(_microphoneBlocked, _model.Phase, _model.IsOffline, _settings.Hotkey);

    public void RefreshPermissions()
    {
        var before = Setup;
        _microphoneBlocked = _recorder.IsBlockedBySettings;
        // The hook goes back in by itself if Windows dropped it (Mac: the tap starts once trust arrives).
        if (!_hotkeys.IsRunning) _hotkeys.Start();
        if (Setup != before) StatusChanged?.Invoke();
    }

    /// <summary>The setup row's button: Windows' microphone privacy page (Mac: <c>requestMicrophone</c>, denied case).</summary>
    public void RequestMicrophone() => _recorder.OpenPrivacySettings();

    // Settings actions

    public void SetHotkey(Shortcut hotkey)
    {
        _settings.Hotkey = hotkey;
        _hotkeys.Shortcut = hotkey;
        RefreshPermissions();
        StatusChanged?.Invoke();
    }

    /// <summary>
    /// Stops reacting to the shortcut while the recorder in Settings listens for a new one. A
    /// locked take is finished and transcribed first: with the shortcut paused nothing could stop
    /// it but Escape or the cap (Mac: <c>pauseHotkey</c>).
    /// </summary>
    public void PauseHotkey(bool paused)
    {
        if (paused && _locked) StopLocked();
        _hotkeys.IsPaused = paused;
    }

    /// <summary>Null is Automatic: the system default input, whatever it is.</summary>
    public void SetMicrophone(string? id, string? name)
    {
        _settings.MicrophoneId = id;
        _settings.MicrophoneName = name;
        _recorder.Select(id);
    }

    /// <summary>
    /// The newest dictation, for the menu: one click gets back words that found no text field.
    /// Copying it is a plain clipboard write the tray does itself (Mac: <c>copyLastDictation</c>).
    /// </summary>
    public string? LastDictation => _history.Items.Count > 0 ? _history.Items[0].Text : null;

    private void DevicesChanged(AudioDevice? inUse, IReadOnlyList<AudioDevice> all)
    {
        if (inUse?.Id != MicrophoneInUse?.Id) _log.Note($"microphone: {inUse?.Name ?? "none"}");
        MicrophoneInUse = inUse;
        InputDevices = all;
        // General's microphone line and list read these; on the Mac the window observes them.
        StatusChanged?.Invoke();
    }

    // Dictation

    private void Handle(HotkeyEvent hotkeyEvent)
    {
        var now = _clock.Now;
        HoldGesture.Action action;
        switch (hotkeyEvent)
        {
            case HotkeyEvent.Down:
                // This keyboard has a Right Ctrl that reaches the app; the "No Right Ctrl?" hint can go.
                if (_settings.Hotkey == Shortcut.RightCtrl) _settings.RightCtrlSeen = true;
                _pressCount++;
                _doubleTap.Down(now);
                if (_locked)
                {
                    // The start of a stop tap, or the shortcut key of a chord: the key up decides.
                    _lockPress = true;
                    _lockChord = false;
                    return;
                }
                action = _gesture.KeyDown(now);
                break;
            case HotkeyEvent.Up:
                if (_locked)
                {
                    var stop = _lockPress && !_lockChord;
                    _lockPress = false;
                    if (stop) StopLocked();
                    return;
                }
                // The second press of a double-tap that started a take: the take goes on hands free.
                if (_doubleTap.Up(now) && IsRecording && _gesture.IsHeld)
                {
                    _gesture.KeyUp(now);
                    Lock();
                    return;
                }
                action = _gesture.KeyUp(now);
                break;
            case HotkeyEvent.Escape:
                _doubleTap.Reset();
                if (_locked)
                {
                    CancelRecording(byEscape: true, chord: false);
                    return;
                }
                action = _gesture.Escape();
                break;
            case HotkeyEvent.KeyBetween:
                _doubleTap.KeyBetween();
                return;
            default:
                _doubleTap.OtherKey();
                if (_locked)
                {
                    // A chord such as Ctrl+C while locked on Right Ctrl: the other key reaches the
                    // app untouched and the take goes on; only the stop tap is undone.
                    if (_lockPress) _lockChord = true;
                    return;
                }
                action = _gesture.OtherKey(now);
                // A chord: the hook forgets the hold too, so the key's release does nothing.
                if (action is HoldGesture.Action.Cancel) _hotkeys.EndHold();
                break;
        }
        switch (action)
        {
            case HoldGesture.Action.Start: BeginRecording(); break;
            case HoldGesture.Action.Finish(var duration): FinishRecording(duration); break;
            case HoldGesture.Action.Cancel: CancelRecording(hotkeyEvent == HotkeyEvent.Escape, hotkeyEvent == HotkeyEvent.OtherKey); break;
        }
    }

    /// <summary>
    /// The take started by the second press of a double-tap keeps recording with the key up. The
    /// hook keeps Escape for it; the pill shows the lock once it is up (see <see cref="Announce"/>).
    /// </summary>
    private void Lock()
    {
        _locked = true;
        _lockPress = false;
        _lockChord = false;
        _hotkeys.Locked = true;
        // Before the announce delay the pill is not up yet; Announce sets the flag after Show then.
        if (_announcedAt is not null) _pill.Locked = true;
        _log.Note("take locked hands free");
    }

    /// <summary>The stop tap of a locked take: transcribed and pasted exactly as at a key up.</summary>
    private void StopLocked()
    {
        _doubleTap.Reset();
        FinishRecording(_clock.Now - _keyDownAt);
    }

    /// <summary>Every end of a locked take (stop, Escape, cap, quit, a failed microphone) comes through here first.</summary>
    private void EndLock()
    {
        if (!_locked) return;
        _locked = false;
        _lockPress = false;
        _lockChord = false;
        _hotkeys.Locked = false;
        _pill.Locked = false;
    }

    /// <summary>
    /// Runs <paramref name="action"/> once this same press has lasted past the chord window. Used
    /// for the "cannot dictate yet" messages, so a stray tap or a chord never raises one. The
    /// gesture keeps following the press although nothing records, so a chord still ends the hold.
    /// </summary>
    private async void WhenHoldIsReal(Action action)
    {
        var press = _pressCount;
        await _clock.Delay(TimeSpan.FromSeconds(HoldGesture.ChordWindow));
        if (_hotkeys.IsHolding && _pressCount == press) action();
    }

    private void BeginRecording()
    {
        var keyDown = _clock.Now;
        // Read fresh at every press: a switch turned off a second ago counts.
        _microphoneBlocked = _recorder.IsBlockedBySettings;
        if (_microphoneBlocked)
        {
            WhenHoldIsReal(() => _toast.Show(MicrophoneOffMessage, OpenSetup));
            return;
        }
        if (_model.Phase is not ModelPhase.Ready)
        {
            WhenHoldIsReal(() => _toast.Show(ModelNotReadyMessage(_model.Phase), OpenSetup));
            return;
        }
        // Open the microphone first; the click and the pill wait until audio actually flows, so
        // everything said after the click is captured, even while a Bluetooth headset switches over.
        _session++;
        var current = _session;
        _keyDownAt = keyDown;
        _announcedAt = null;
        _holdConfirmed = false;
        _gate.Begin(keyDown);
        IsRecording = true;
        _ = StartRecorder(current);
        _ = GiveUpIfNoAudio(current);
        _ = AnnounceWhenHoldIsReal(current);
        _ = StopAtCap(current);
    }

    private async Task StartRecorder(int current)
    {
        try { await _recorder.StartAsync(current); }
        catch (Exception e)
        {
            if (IsRecording && _session == current) Abandon(e.Message);
        }
    }

    private async Task GiveUpIfNoAudio(int current)
    {
        await _clock.Delay(TimeSpan.FromSeconds(StartGate.Timeout));
        if (_session != current || !IsRecording || !_gate.TimedOut(_clock.Now)) return;
        Abandon("The microphone did not start. Try again, or pick another one in Settings.");
    }

    /// <summary>
    /// The click and the pill wait for a real hold. Until then this could be a tap on the key or
    /// a quick chord, and those must make no sound and show nothing. A slower chord (up to
    /// <see cref="HoldGesture.ChordWindow"/>) is cancelled silently after the fact. The microphone
    /// is already recording, so nothing said in this time is lost.
    /// </summary>
    private async Task AnnounceWhenHoldIsReal(int current)
    {
        await _clock.Delay(TimeSpan.FromSeconds(HoldGesture.AnnounceAfter));
        if (_session != current || !IsRecording) return;
        _holdConfirmed = true;
        if (_gate.CurrentPhase is StartGate.Phase.Listening) Announce();
        // The microphone is slow to wake (a Bluetooth headset switching over): the pill is there
        // at once, dimmed and still. The click comes when audio flows.
        else
        {
            _pill.ShowStarting();
            if (_locked) _pill.Locked = true;
        }
    }

    private async Task StopAtCap(int current)
    {
        await _clock.Delay(MaxRecording);
        if (_session != current || !IsRecording) return;
        _cappedDictation = current;
        // The hook forgets the hold, so the key's real release later does nothing.
        _hotkeys.EndHold();
        if (_locked) StopLocked();
        else Handle(HotkeyEvent.Up);
    }

    /// <summary>
    /// The first real audio of a dictation. If the hold is already real, the user now hears the
    /// click and sees the bars; otherwise that happens when the hold becomes real.
    /// </summary>
    private void AudioFlowing(int session)
    {
        if (session != _session || !IsRecording || !_gate.AudioFlowing()) return;
        if (_holdConfirmed) Announce();
    }

    /// <summary>
    /// <see cref="MicrophoneAccess.ZeroAudioLimit"/> of pure zeros: Windows hands the app silence
    /// when a privacy switch is off or the microphone is muted. No Mac counterpart (macOS refuses the open instead); ends the take as
    /// a microphone that never started does, but with the reason.
    /// </summary>
    private void MicrophoneWentSilent(int session)
    {
        if (session != _session || !IsRecording) return;
        Abandon(MicrophoneSilentMessage);
    }

    /// <summary>The click and the live pill: from here on the user is being heard, and knows it.</summary>
    private void Announce()
    {
        _announcedAt = _clock.Now;
        if (_settings.PlaySounds) _sounds?.PlayStart();
        _pill.Show();
        if (_locked) _pill.Locked = true;
        StartLiveText();
    }

    // Live text

    /// <summary>
    /// Opens the live text view and starts the preview, when the setting is on. Here at the click,
    /// not at key down, so a tap or a quick chord never flashes a view. With the setting off
    /// nothing at all runs.
    /// </summary>
    private void StartLiveText()
    {
        if (_live is not null || _liveText is null || !_settings.LiveText) return;
        var languages = _settings.Languages;
        if (_transcriber.StartPreview(languages) is not { } preview) return;
        _live = new LiveTake(_session, preview, languages, _clock.Now);
        _liveText.Show();
        _ = RunLiveText(_live);
    }

    /// <summary>
    /// One tick at a time, each started no earlier than <see cref="LivePacing.NextStart"/> allows
    /// after the one before: a second apart on a fast machine, further apart where a tick is
    /// slow, so the preview never takes more than about a third of the time. Audio that arrives
    /// meanwhile simply goes to the next tick.
    /// </summary>
    private async Task RunLiveText(LiveTake live)
    {
        double next = live.Started + LivePacing.Interval;
        while (true)
        {
            try { await _clock.Delay(TimeSpan.FromSeconds(Math.Max(0, next - _clock.Now)), live.Stop.Token); }
            catch (OperationCanceledException) { return; }
            if (_live != live) return;
            double started = _clock.Now;
            await LiveTick(live, started);
            double ended = _clock.Now;
            live.BusySeconds += ended - started;
            if (_live != live) return;
            next = LivePacing.NextStart(started, ended);
        }
    }

    /// <summary>Hands the preview the audio since the last tick and shows what it makes of the take so far. Never throws.</summary>
    private async Task LiveTick(LiveTake live, double started)
    {
        var fresh = _recorder.SamplesSince(live.Session, live.Read);
        live.Read += fresh.Length;
        (string Settled, string Tentative)? text;
        try { text = await live.Preview.TickAsync(fresh, live.Stop.Token); }
        catch (Exception e)
        {
            // The preview is a nicety: a failure shows nothing new and the take goes on.
            Trace.WriteLine($"Cypher live text tick failed: {e}");
            text = null;
        }
        if (text is not { } shown)
        {
            // Skipped (the engine was busy, or the take ended): the preview keeps this audio for its next tick.
            live.Skipped++;
            return;
        }
        double seconds = _clock.Now - started;
        live.Ticks++;
        live.TickSeconds += seconds;
        live.LongestTick = Math.Max(live.LongestTick, seconds);
        if (_live != live) return;
        var (settled, tentative) = PreviewRules(shown.Settled, shown.Tentative, live.Languages);
        _liveText!.Update(settled, tentative);
    }

    /// <summary>
    /// The cheap, stable part of the text rules on the preview: the same TextPipeline as the
    /// pasted text, without the final full stop and the join. The whole is tidied together, so
    /// the tentative part does not get a capital of its own; the settled part is the start of it.
    /// </summary>
    private (string Settled, string Tentative) PreviewRules(string settled, string tentative, IReadOnlyList<DictationLanguage> languages)
    {
        var candidates = Fillers.Candidates(languages, null);
        string Rules(string text) =>
            TextPipeline.Apply(text, candidates, _settings.RemoveFillers, _settings.RemoveVerbalFillers, _dictionary.Entries);
        var settledOut = Rules(settled);
        var whole = Rules(settled.Length == 0 ? tentative : tentative.Length == 0 ? settled : settled + " " + tentative);
        var tentativeOut = whole.StartsWith(settledOut, StringComparison.Ordinal) ? whole[settledOut.Length..].TrimStart() : Rules(tentative);
        return (settledOut, tentativeOut);
    }

    /// <summary>
    /// Every end of a take comes through here: the preview stops, the view closes and the timing
    /// log gets the counts. Returns the preview for the final transcription to reuse.
    /// </summary>
    private ILivePreview? EndLiveText()
    {
        if (_live is not { } live) return null;
        _live = null;
        live.Stop.Cancel();
        _liveText!.Hide();
        var mean = live.Ticks == 0 ? 0 : live.TickSeconds / live.Ticks * 1000;
        var span = _clock.Now - live.Started;
        // Busy: the share of the take a tick was running, which LivePacing keeps near or under a third.
        var busy = span <= 0 ? 0 : live.BusySeconds / span * 100;
        _log.Note(string.Create(CultureInfo.InvariantCulture,
            $"live text: {live.Ticks} ticks, {live.Skipped} skipped, mean tick {mean:F0} ms, longest {live.LongestTick * 1000:F0} ms, busy {busy:F0}%"));
        return live.Preview;
    }

    /// <summary>Gives up on a dictation whose microphone never delivered audio.</summary>
    private void Abandon(string message)
    {
        EndLock();
        EndLiveText();
        IsRecording = false;
        _gate.End();
        _gesture = new HoldGesture();
        // The hook forgets the hold too: Escape is not swallowed for a dictation that is gone,
        // and the key's release does nothing.
        _hotkeys.EndHold();
        _pill.Hide();
        _toast.Show(message);
        _ = CancelAndLog(_keyDownAt, null, null, _settings.Languages, "no audio, gave up");
    }

    private void FinishRecording(double duration)
    {
        if (!IsRecording) return;
        EndLock();
        var preview = EndLiveText();
        IsRecording = false;
        var keyUp = _clock.Now;
        var keyDown = _keyDownAt;
        var announced = _announcedAt;
        // Read once at key up, so the log names the languages this dictation was transcribed with.
        var languages = _settings.Languages;
        var dictation = _session;
        if (!_holdConfirmed)
        {
            // A tap on the key, shorter than the hold threshold: no click was played and no pill
            // shown, so it ends as quietly as it began.
            _gate.End();
            _ = CancelAndLog(keyDown, keyUp, null, languages, "tap, released before the hold threshold");
            return;
        }
        if (_gate.End() != StartGate.Outcome.Finish)
        {
            _pill.Hide();
            // Released before any audio arrived: there was no click, so nothing is lost silently.
            if (duration >= HoldGesture.ShortPress)
                _toast.Show("The microphone was not ready yet. " + (_settings.PlaySounds ? "Wait for the click." : "Wait for the bars to light up."));
            _ = CancelAndLog(keyDown, keyUp, null, languages, "released before audio");
            return;
        }
        // From here until the paste the pill shows its travelling point instead of the bars.
        _pill.ShowProcessing(dictation);
        // Reaching here means the hold was real and audio flowed, so the start click has played.
        if (_settings.PlaySounds) _sounds?.PlayStop();
        var released = _clock.Now;
        // Read the text around the cursor now, while the speech is transcribed.
        PendingContextRead probe;
        try { probe = _probe.Start(); }
        catch (Exception e)
        {
            // Unknown context, and not safe for History, rather than a dictation lost at key up.
            Trace.WriteLine($"Cypher context read did not start: {e}");
            probe = new PendingContextRead("unknown", _clock.Now, Task.FromResult(ContextRead.Failed("unknown")));
        }
        // An earlier dictation still on its way pastes first, so what was just read around the
        // cursor will be out of date by the time this one pastes.
        var afterEarlier = PendingDictations > 0;
        PendingDictations++;
        var previous = _pasteTail;
        var turn = new TaskCompletionSource();
        _pasteTail = turn.Task;
        _ = Deliver(duration, released, probe, languages, dictation, previous, turn, afterEarlier, keyDown, keyUp, announced, preview);
    }

    /// <summary>Throws the take away and logs it. Never faults: a failure is logged, not lost.</summary>
    private async Task CancelAndLog(double keyDown, double? keyUp, double? announced, IReadOnlyList<DictationLanguage> languages, string result)
    {
        RecorderTiming timing;
        try { timing = await _recorder.CancelAsync(); }
        catch (Exception e)
        {
            Trace.WriteLine($"Cypher recorder cancel failed: {e}");
            timing = new RecorderTiming();
            result += $" | recorder cancel failed: {e.GetType().Name}: {e.Message}";
        }
        try { _log.Dictation(keyDown, keyUp, announced, timing, languages, result); }
        catch (Exception e) { Trace.WriteLine($"Cypher timing log failed: {e}"); }
    }

    /// <summary>Waits for the dictation released before this one; how it ended does not matter here.</summary>
    private static async Task AfterEarlier(Task? earlier)
    {
        if (earlier is null) return;
        try { await earlier; }
        catch (Exception) { /* that dictation dealt with its own failure */ }
    }

    /// <summary>
    /// Everything after key up, for one dictation. Nothing thrown in here (the recorder, the probe,
    /// the text rules, the paster, the history) may strand the flow: the pill is released, the
    /// count of pending dictations comes down, and <paramref name="turn"/> completes, always and
    /// never before the earlier dictation's, so the next paste still waits its turn.
    /// </summary>
    private async Task Deliver(double duration, double released, PendingContextRead probe, IReadOnlyList<DictationLanguage> languages,
                               int dictation, Task? previous, TaskCompletionSource turn, bool afterEarlier,
                               double keyDown, double keyUp, double? announced, ILivePreview? preview)
    {
        var timing = new RecorderTiming();
        var recorded = "";
        // TranscribeAndPaste releases the pill itself; before it runs, this method has to.
        var pillHandedOver = false;
        string outcome;
        try
        {
            (var recording, timing) = await _recorder.StopAsync();
            recorded = recording.Duration.TotalSeconds.ToString("F2", CultureInfo.InvariantCulture) + " s recorded | ";
            pillHandedOver = true;
            outcome = await TranscribeAndPaste(recording, duration, released, probe, languages, dictation, previous, turn, afterEarlier, preview);
            if (preview is { ReusedWindows: > 0 } p) outcome += $" | live text reused {p.ReusedWindows} windows";
        }
        catch (Exception e)
        {
            Trace.WriteLine($"Cypher dictation failed: {e}");
            outcome = $"failed: {e.GetType().Name}: {e.Message}";
            // Before the paste the words are lost and the user should know; after it (the history
            // add) they arrived, and a message would only confuse.
            if (!turn.Task.IsCompleted) Safely(() => _toast.Show(FailedMessage));
        }
        finally
        {
            if (!pillHandedOver) Safely(() => _pill.EndProcessing(dictation));
            // A take that ended without a paste ("too short", a failed transcription, an error)
            // still waits its turn, so a later dictation can never paste before an earlier one.
            if (!turn.Task.IsCompleted)
            {
                await AfterEarlier(previous);
                turn.TrySetResult();
            }
            PendingDictations--;
        }
        Safely(() => _log.Dictation(keyDown, keyUp, announced, timing, languages, recorded + outcome));
    }

    /// <summary>For the clean-up steps of <see cref="Deliver"/>: one failing must not stop the others.</summary>
    private static void Safely(Action action)
    {
        try { action(); }
        catch (Exception e) { Trace.WriteLine($"Cypher: {e}"); }
    }

    /// <summary>
    /// The read at the point of use (Mac: <c>ContextProbe.finished()</c>): taken at once if it is
    /// back, else waited for only what is left of the 50 ms counted from key up. Late is unknown.
    /// </summary>
    private async Task<ContextRead> ReadWithin(PendingContextRead probe, TimeSpan limit)
    {
        if (probe.Finished.IsCompleted) return await probe.Finished;
        var left = limit - TimeSpan.FromSeconds(_clock.Now - probe.StartedAt);
        if (left > TimeSpan.Zero)
        {
            using var stop = new CancellationTokenSource();
            var timer = _clock.Delay(left, stop.Token);
            await Task.WhenAny(probe.Finished, timer);
            stop.Cancel();
            if (probe.Finished.IsCompleted) return await probe.Finished;
        }
        return ContextRead.Failed(probe.App);
    }

    /// <summary>
    /// Returns what happened, for the timing log. <paramref name="earlier"/> is the dictation
    /// released before this one; its paste comes first. <paramref name="contextOutdated"/>: that
    /// one had not pasted yet when the text around the cursor was read, so the read is not used.
    /// </summary>
    private async Task<string> TranscribeAndPaste(Recording recording, double duration, double released, PendingContextRead probe,
                                                  IReadOnlyList<DictationLanguage> languages, int dictation, Task? earlier,
                                                  TaskCompletionSource turn, bool contextOutdated, ILivePreview? preview)
    {
        // Whatever the outcome (nothing said, nothing to paste, an error), the pill must not stay.
        try
        {
            if (!HoldGesture.ShouldTranscribe(duration, recording.VoicedDuration.TotalSeconds)) return "too short";
            Transcription result;
            try
            {
                // Transcription may overlap the earlier dictation's; only the paste waits for it.
                result = preview is null
                    ? await _transcriber.TranscribeAsync(recording.Samples, languages, _lastLanguage)
                    : await _transcriber.TranscribeAsync(recording.Samples, languages, _lastLanguage, preview);
            }
            catch (Exception)
            {
                _toast.Show("Could not transcribe that. Try again.");
                return "transcription failed";
            }
            await AfterEarlier(earlier);
            var raw = result.Text;
            var chosen = Describe(result);
            if (result.Decision is { } decided && raw.Length > 0) _lastLanguage = (decided.Language, _clock.WallNow);
            // The text rules for the languages this take may be in; a filler that is a word in one
            // of them stays. The live preview runs the same pipeline.
            var candidates = Fillers.Candidates(languages, result.Decision?.Language);
            var tidy = TextPipeline.Apply(raw, candidates, _settings.RemoveFillers, _settings.RemoveVerbalFillers, _dictionary.Entries);
            var read = await ReadWithin(probe, FocusReading.Limit);
            // Last: a finished statement the engine left open gets its full stop (see SentenceEnd).
            // Not in a terminal, where a dictation is usually a command.
            var language = result.Decision?.Language ?? (languages.Count == 1 ? languages[0] : null);
            var text = read.IsTerminal ? tidy : SentenceEnd.Close(tidy, language, candidates);
            if (text.Length == 0) return chosen + "nothing to paste";
            // Join the text around the cursor: a space after earlier words, no forced capital in
            // the middle of a sentence, and one space after the dictation to go on typing.
            Joiner.Context context = contextOutdated ? new Joiner.Context.Unknown() : read.Context;
            Joiner.Following following = contextOutdated ? new Joiner.Following.Unknown() : read.Following;
            var join = Joiner.Decide(context, read.App, _clock.Now, _pasteMemory.Last, _pasteMemory.Activity, text,
                                     keepCapitals: _dictionary.Entries.Select(e => e.Written), following: following, names: _names);
            var pasted = Joiner.Apply(join, text);
            // What the user reads as the dictation: History, the clipboard when pasting is
            // impossible, Copy Last Dictation and the setup check never carry the trailing space.
            var joined = Joiner.ApplyWithoutTrailingSpace(join, text);
            var source = context is Joiner.Context.Unknown ? "fallback" : "read";
            // The pill goes in the same moment the text arrives, never after it.
            _pill.EndProcessing(dictation);
            var outcome = await _paster.PasteAsync(pasted, joined);
            // This dictation's paste is done: the next one may go now, before the History add below.
            turn.TrySetResult();
            if (outcome.WasPasted)
            {
                _pasteMemory.Remember(read.App, pasted, _clock.Now);
                LastPastedText = joined.Trim();
                CompletedDictations++;
                Pasted?.Invoke(CompletedDictations, LastPastedText);
                // The paste was sent anyway, but what is in front takes no text. The words are in
                // History; say where the one-click way back is.
                if (read.HasNoTextField) _toast.Show("No text field in front? Your words are in the menu: Copy Last Dictation.");
                else if (_cappedDictation == dictation) _toast.Show("Stopped at 10 minutes.");
                else if (outcome.PreviousClipboardLost) _toast.Show(ClipboardLostMessage);
            }
            else
            {
                _toast.Show(BlockerMessage(outcome.Blocker!.Value));
            }
            // Saved after the paste, so the paste never waits on the history. Whatever was said
            // into a password field is not kept, and neither is anything said where that cannot
            // be ruled out: a read still running gets up to a second, then the words stay out.
            var secure = await SecureCheck(probe);
            if (secure.IsSafeForHistory) _history.Add(joined.Trim(' '), _clock.WallNow);
            return chosen + $"join ({source}): {join.Reason}" + (join.Space ? ", leading space" : "")
                + (join.LowercaseFirst ? ", first word lowered" : "") + (join.TrailingSpace ? ", trailing space" : "")
                + (secure.IsSafeForHistory ? "" : $", not kept in history ({(secure.IsSecureField ? "password field" : "field not known")})");
        }
        finally
        {
            _pill.EndProcessing(dictation);
        }
    }

    /// <summary>The finished read for the History decision, waited for up to <see cref="SecureCheckWait"/>.</summary>
    private Task<ContextRead> SecureCheck(PendingContextRead probe) =>
        ReadWithin(probe, TimeSpan.FromSeconds(_clock.Now - probe.StartedAt) + SecureCheckWait);

    /// <summary>
    /// The Mac's copiedOnly messages, for the Windows reasons. <see cref="PasteBlocker.ClipboardUnavailable"/>
    /// has no Mac case: nothing was pasted or copied, so it points to the menu as the Mac does
    /// when the words found no text field.
    /// </summary>
    public static string BlockerMessage(PasteBlocker blocker) => blocker switch
    {
        PasteBlocker.ElevatedTarget => "The window in front runs as administrator, so Cypher cannot paste. The text is on the clipboard.",
        PasteBlocker.InjectionFailed => "Windows blocked the paste. The text is on the clipboard.",
        _ => "Another app is holding the clipboard, so Cypher cannot paste. Your words are in the menu: Copy Last Dictation.",
    };

    /// <summary>Something must still happen before the app may quit: a dictation to paste, or the user's clipboard to put back.</summary>
    public bool HasWorkBeforeQuit => IsRecording || PendingDictations > 0 || _paster.HasPendingRestore;

    /// <summary>
    /// Called when the app is asked to quit: a dictation in progress is finished and pasted
    /// first, with an upper limit so quitting can never hang, then the user's clipboard is put back.
    /// </summary>
    public async Task FinishBeforeQuit()
    {
        if (IsRecording) FinishRecording(HoldGesture.ShortPress);
        var deadline = _clock.Now + QuitDeadline.TotalSeconds;
        while (PendingDictations > 0 && _clock.Now < deadline)
            await _clock.Delay(TimeSpan.FromMilliseconds(50));
        await _paster.FinishRestoreAsync();
    }

    /// <summary>The last moment before the process ends: history writes and log lines still queued reach the disk.</summary>
    public void WillTerminate()
    {
        _history.WaitForWrites();
        _log.Flush().Wait(TimeSpan.FromSeconds(1));
    }

    /// <summary>
    /// <paramref name="byEscape"/>: the user pressed Escape. <paramref name="chord"/>: another key
    /// came within the chord window; the pill, if it is up already, goes without its fade, no
    /// stop click plays, and nothing is transcribed or pasted.
    /// </summary>
    private void CancelRecording(bool byEscape, bool chord)
    {
        if (!IsRecording) return;
        EndLock();
        EndLiveText();
        IsRecording = false;
        _gate.End();
        _pill.Hide(immediately: chord);
        // A long take that ends on purpose says so; without this a deliberate cancel and a crash
        // would look the same. Short ones go quietly.
        if (byEscape && _clock.Now - _keyDownAt >= CancelNoticeAfter) _toast.Show("Dictation cancelled.");
        _ = CancelAndLog(_keyDownAt, null, _announcedAt, _settings.Languages, "cancelled");
    }

    /// <summary>The language choice for the timing log: winner, why, each candidate's score and what it cost.</summary>
    public static string Describe(Transcription result)
    {
        if (result.Decision is not { } decision) return "";
        var c = CultureInfo.InvariantCulture;
        var scores = decision.Scores.Select(s =>
            $"{s.Language.Code()} {s.Total.ToString("F2", c)} (confidence {s.Confidence.ToString("F2", c)}, real words {(s.RealWords is { } r ? r.ToString("F2", c) : "-")})");
        return $"chose {decision.Language.Code()} by {decision.Reason.RawValue()}: " + string.Join(", ", scores)
            + $" | choice +{result.ChoiceMilliseconds.ToString("F0", c)} ms, {result.Decodes} decodes | ";
    }

    /// <summary>Something failed between key up and the paste; the words are lost.</summary>
    public const string FailedMessage = "Something went wrong with that dictation. Try again.";

    /// <summary>The paste went through, but the user's clipboard from before could not be kept (too large or too slow to copy).</summary>
    public const string ClipboardLostMessage = "Your previous clipboard was too large to keep.";

    public const string MicrophoneOffMessage = "Microphone access is off. Turn it on in Settings.";

    /// <summary>Pure zeros come from either cause, and the app cannot tell which, so both are named.</summary>
    public const string MicrophoneSilentMessage = "No sound from the microphone. It is muted, or microphone access is off in Settings.";

    public static string ModelNotReadyMessage(ModelPhase phase) => phase switch
    {
        ModelPhase.Downloading d => $"The speech model is downloading ({(int)(d.Progress.Fraction * 100)}%).",
        ModelPhase.Failed => "The speech model is missing. Click the Cypher icon to fix it.",
        _ => "The speech model is still loading.",
    };
}
