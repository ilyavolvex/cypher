using Cypher.Core;

namespace Cypher.Logic.Overlay;

/// <summary>
/// The pill's states and motion without a window: a port of <c>PillPanel</c> in <c>Pill.swift</c>.
/// The window calls the same methods <see cref="Interfaces.IPill"/> has, then once per rendered
/// frame calls <see cref="Frame"/> and draws <see cref="Content"/> at <see cref="Opacity"/>.
/// <see cref="Presented"/> asks the window to place itself and come up; <see cref="Removed"/>
/// asks it to leave the screen. Time is passed in, so tests drive it without waiting.
/// </summary>
public sealed class PillModel
{
    /// <summary>Entry and exit lengths in seconds. Opacity only: the pill never moves.</summary>
    public const double FadeIn = 0.12, FadeOut = 0.09;

    private enum Phase { Hidden, Starting, Recording, Processing }

    private Phase _phase = Phase.Hidden;
    private int _dictation;
    private LevelMeter _meter = new();
    /// <summary>
    /// Where the last dictation left the meter's windows. The next one starts from them, so its
    /// first word is already drawn at the right size. Not saved: a guess is fine after a launch.
    /// </summary>
    private LevelMeter.Windows _windows = LevelMeter.Windows.Typical;
    private double _lastTick;
    private double _processingSince;
    /// <summary>
    /// An earlier dictation still being transcribed while a newer recording took the pill over.
    /// If the newer one ends without text of its own, the pill goes back to this one.
    /// </summary>
    private (int Dictation, double Since)? _background;

    /// <summary>Counts presentations and dismissals, so a fade out overtaken by a new recording does not hide the pill.</summary>
    private int _presentation;
    private int? _removeAfterFade;
    private Fade _fade = Fade.Steady(0);

    public PillContent Content { get; private set; } = PillContent.Resting;

    /// <summary>
    /// The live take runs hands free: the mark shows its closed ring. Only drawn while the bars
    /// are live; a new recording, processing and hiding all clear it.
    /// </summary>
    public bool Locked
    {
        get => _locked;
        set
        {
            _locked = value && _phase == Phase.Recording;
            if (Content is PillContent.Bars bars) Content = bars with { Locked = _locked };
        }
    }

    private bool _locked;
    /// <summary>The window should be shown (it may still be fading).</summary>
    public bool IsOnScreen { get; private set; }

    /// <summary>Supplies the audio captured since the previous frame.</summary>
    public Func<(float[] Samples, double SampleRate)?>? AudioSource { get; set; }

    /// <summary>Place the window on the active monitor, reassert topmost, show it without activation.</summary>
    public event Action? Presented;
    /// <summary>Take the window off screen.</summary>
    public event Action? Removed;

    public double Opacity(double now) => _fade.At(now);

    /// <summary>
    /// True while something moves: live bars, the travelling point, or a fade. Rendering stops
    /// otherwise (the Mac invalidates its display link); the starting state is still.
    /// </summary>
    public bool NeedsFrames(double now) =>
        _phase is Phase.Recording or Phase.Processing || _removeAfterFade is not null || !_fade.IsDone(now);

    /// <summary>Shows the live bars. Also takes over a pill still processing the previous dictation.</summary>
    public void Show(double now)
    {
        KeepProcessingInBackground();
        _phase = Phase.Recording;
        _locked = false;
        _meter = new LevelMeter(_windows);
        Content = new PillContent.Bars(PillMetrics.Heights(_meter.Levels));
        Present(now);
        _lastTick = now;
    }

    /// <summary>Dimmed and still while the microphone is not delivering audio yet.</summary>
    public void ShowStarting(double now)
    {
        if (_phase == Phase.Recording) return;
        KeepProcessingInBackground();
        _phase = Phase.Starting;
        Content = new PillContent.Starting();
        Present(now);
    }

    /// <summary>Key released, text on its way: bars rest and the mark starts to travel.</summary>
    public void ShowProcessing(int dictation, double now)
    {
        if (_phase != Phase.Recording) return;
        _phase = Phase.Processing;
        _locked = false;
        _dictation = dictation;
        _processingSince = now;
        Content = new PillContent.Processing(0);
    }

    /// <summary>The dictation is done: the pill goes, unless it has moved on to a newer one.</summary>
    public void EndProcessing(int dictation, double now)
    {
        if (_background?.Dictation == dictation) _background = null;
        if (_phase != Phase.Processing || _dictation != dictation) return;
        Hide(false, now);
    }

    /// <summary>
    /// Hides the pill, or goes back to an earlier dictation still processing. The short fade
    /// starts at once. <paramref name="immediately"/> skips it, for a chord.
    /// </summary>
    public void Hide(bool immediately, double now)
    {
        if (_background is { } background)
        {
            _background = null;
            _phase = Phase.Processing;
            _dictation = background.Dictation;
            _processingSince = background.Since;
            Content = new PillContent.Processing(PillArt.Wave(now - background.Since));
            Present(now);
            return;
        }
        _phase = Phase.Hidden;
        _locked = false;
        Dismiss(immediately, now);
    }

    /// <summary>One rendered frame: feeds the meter, moves the bars or the point, finishes fades.</summary>
    public void Frame(double now)
    {
        switch (_phase)
        {
            case Phase.Recording:
                if (AudioSource?.Invoke() is { } audio) _meter.Input(audio.Samples, audio.SampleRate);
                _meter.Tick(now - _lastTick);
                _windows = _meter.CurrentWindows;
                Content = new PillContent.Bars(PillMetrics.Heights(_meter.Levels), _locked);
                break;
            case Phase.Processing:
                Content = new PillContent.Processing(PillArt.Wave(now - _processingSince));
                break;
        }
        _lastTick = now;
        if (_removeAfterFade is { } presentation && _fade.IsDone(now))
        {
            _removeAfterFade = null;
            if (presentation == _presentation) TakeOff();
        }
    }

    private void KeepProcessingInBackground()
    {
        if (_phase == Phase.Processing) _background = (_dictation, _processingSince);
    }

    /// <summary>A pill already fully up (taking over, or starting turning live) just stays.</summary>
    private void Present(double now)
    {
        _presentation++;
        _removeAfterFade = null;
        double current = IsOnScreen ? _fade.At(now) : 0;
        IsOnScreen = true;
        Presented?.Invoke();
        if (current == 1 && _fade.To == 1) return;
        _fade = new Fade(current, 1, now, FadeIn, EaseOut: true);
    }

    private void Dismiss(bool immediately, double now)
    {
        _presentation++;
        if (!IsOnScreen) return;
        if (immediately)
        {
            _fade = Fade.Steady(0);
            TakeOff();
            return;
        }
        // NSAnimationContext with no timing function: linear.
        _fade = new Fade(_fade.At(now), 0, now, FadeOut, EaseOut: false);
        _removeAfterFade = _presentation;
    }

    private void TakeOff()
    {
        IsOnScreen = false;
        Removed?.Invoke();
    }
}
