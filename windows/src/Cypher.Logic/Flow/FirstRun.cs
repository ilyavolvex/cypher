using Cypher.Logic.Input;
using Cypher.Logic.Interfaces;

namespace Cypher.Logic.Flow;

/// <summary>
/// The second stage of the first-run window, once every step is done: a field to try one
/// dictation. Mac counterpart: <c>SetupView.tryStage</c>. Success only when the words are in
/// this field: a paste anywhere else (another window had the keyboard) is not the moment to say
/// the user is done.
/// </summary>
/// <remarks>
/// Called on the controller's thread. The window calls <see cref="Appeared"/> when the stage comes
/// up, <see cref="FieldChanged"/> on every edit of its field, and <see cref="Pasted"/> from the
/// controller's <c>Pasted</c> event; it redraws on <see cref="Changed"/>.
/// </remarks>
public sealed class TryStage(IClock clock, Func<Shortcut> hotkey, Func<bool> rightCtrlSeen)
{
    /// <summary>How long after a paste the words must be in the field (Mac: one second).</summary>
    public static readonly TimeSpan ArrivalWait = TimeSpan.FromSeconds(1);
    /// <summary>How long nothing must happen before the missing-key hint (Mac: 20 seconds).</summary>
    public static readonly TimeSpan HintAfter = TimeSpan.FromSeconds(20);

    public const string Heading = "Ready";
    public const string Placeholder = "Try it here";
    public const string ChangeShortcut = "Change Shortcut…";
    public const string Done = "Done";

    private int? _dictationsAtStart;
    private int _completed;
    private string? _lastPasted;
    private string _field = "";

    public bool Dictated { get; private set; }
    /// <summary>A dictation was pasted but did not arrive in the field: another window had the keyboard.</summary>
    public bool MissedField { get; private set; }
    /// <summary>Nothing has happened for a while and Right Ctrl was never seen: this keyboard may lack it.</summary>
    public bool KeyHint { get; private set; }

    public event Action? Changed;

    public string Line => $"Hold {hotkey().Name} and speak. Let go and your words appear.";

    /// <summary>The one quiet line under the field; empty when there is nothing to say.</summary>
    public string Footer =>
        Dictated ? "That is all there is to it. Cypher lives in the tray."
        : MissedField ? $"Click the field, then hold {hotkey().Name} again."
        : KeyHint && hotkey() == Shortcut.RightCtrl ? "No Right Ctrl? Click the shortcut and press another key."
        : "";

    /// <param name="completedDictations">The controller's count when the stage came up.</param>
    public void Appeared(int completedDictations)
    {
        _dictationsAtStart = completedDictations;
        _completed = completedDictations;
        _ = ShowHintLater();
    }

    public void FieldChanged(string text)
    {
        _field = text;
        Check();
    }

    /// <param name="completedDictations">The controller's count after this paste.</param>
    /// <param name="text">The dictation as the user reads it (the controller's <c>LastPastedText</c>).</param>
    public void Pasted(int completedDictations, string text)
    {
        _completed = completedDictations;
        _lastPasted = text;
        if (_dictationsAtStart is not { } start || completedDictations <= start) return;
        KeyHint = false;
        Check();
        _ = CheckArrivalLater(completedDictations);
        Changed?.Invoke();
    }

    private async Task CheckArrivalLater(int count)
    {
        // The paste reaches the field a moment after it is sent. Still not there by then: it
        // went to the window that had the keyboard.
        await clock.Delay(ArrivalWait);
        if (!Dictated && _completed == count)
        {
            MissedField = true;
            Changed?.Invoke();
        }
    }

    private async Task ShowHintLater()
    {
        await clock.Delay(HintAfter);
        if (!Dictated && hotkey() == Shortcut.RightCtrl && !rightCtrlSeen())
        {
            KeyHint = true;
            Changed?.Invoke();
        }
    }

    private void Check()
    {
        if (Dictated || _dictationsAtStart is not { } start || _completed <= start
            || string.IsNullOrEmpty(_lastPasted) || !_field.Contains(_lastPasted, StringComparison.Ordinal)) return;
        Dictated = true;
        MissedField = false;
        Changed?.Invoke();
    }
}

/// <summary>
/// When the first-run window opens and closes by itself. Mac counterpart: the setup window part
/// of <c>AppDelegate.swift</c>. Quiet start: nothing appears unless something is missing.
/// </summary>
/// <remarks>
/// <para>
/// Two kinds of launch. A first-time setup (setup never finished on this PC) opens the window at
/// once with the keyboard, and only the user closes it. A user who finished setup before gets a
/// quiet start: right after a Windows sign-in the steps can read as not ready for a few seconds,
/// so nothing is decided for <see cref="SettleTime"/>. Only a step still missing after that opens
/// the window, without the keyboard (the user may be typing elsewhere by then). While settling,
/// <see cref="Settling"/> is true so the tray holds back its "needs you" signals too.
/// </para>
/// <para>
/// A window that opened by itself for such a user closes by itself once everything is ready,
/// unless the user has touched it (<see cref="Touched"/>) or asked for it (<see cref="Requested"/>).
/// </para>
/// <para>
/// The shell calls these on the controller's thread and acts on the answers; the end of the
/// settle time arrives through <see cref="Settled"/> on the same thread (the clock's await
/// comes back to it).
/// </para>
/// </remarks>
public sealed class SetupWindowPolicy(IClock clock)
{
    /// <summary>
    /// How long a returning launch waits before a missing step may open the window. About as long
    /// as a busy machine takes after sign-in to bring up audio devices and disk caches.
    /// </summary>
    public static readonly TimeSpan SettleTime = TimeSpan.FromSeconds(20);

    /// <summary>
    /// <see cref="FrontIfOpen"/>: only an open window comes forward, without focus.
    /// <see cref="Close"/>: the window opened by itself, nobody touched it, and nothing is missing any more.
    /// </summary>
    public enum Show { No, WithoutFocus, FrontIfOpen, Close }

    /// <summary>Who put the window on screen; decides whether it may close by itself.</summary>
    private enum Opener { None, FirstRun, User, Itself }

    /// <summary>The user closed the window; it is not pushed back until they ask from the menu.</summary>
    private bool _dismissed;
    private bool _needsSetup;
    private bool _complete;
    /// <summary>Setup was complete once: before this launch, or earlier in this run.</summary>
    private bool _finished;
    private Opener _opener;
    private bool _touched;
    private CancellationTokenSource? _settle;

    /// <summary>A returning launch is inside its settle time: no window opens by itself and the tray stays calm.</summary>
    public bool Settling { get; private set; }

    /// <summary>
    /// The settle time ended. Carries <see cref="Show.WithoutFocus"/> when a step is still missing
    /// (and the window is neither open nor dismissed), <see cref="Show.No"/> otherwise. Raised once.
    /// </summary>
    public event Action<Show>? Settled;

    /// <summary>
    /// At launch: whether to show the window now, taking focus. <paramref name="finishedBefore"/>:
    /// setup was finished on this PC before (see the shell for the rule).
    /// </summary>
    public bool Launch(SetupCheck setup, bool finishedBefore)
    {
        _needsSetup = setup.NeedsWindow;
        _complete = setup.IsComplete;
        _finished = finishedBefore || setup.IsComplete;
        if (!finishedBefore)
        {
            // First-time setup, exactly as before: the window at once, with the keyboard.
            if (setup.NeedsWindow) _opener = Opener.FirstRun;
            return setup.NeedsWindow;
        }
        Settling = true;
        _settle = new CancellationTokenSource();
        _ = SettleAsync(_settle.Token);
        return false;
    }

    private async Task SettleAsync(CancellationToken stop)
    {
        try { await clock.Delay(SettleTime, stop); }
        catch (OperationCanceledException) { return; }
        Settling = false;
        var show = Show.No;
        if (_needsSetup && !_dismissed && _opener == Opener.None)
        {
            show = Show.WithoutFocus;
            OpenedByItself();
        }
        Settled?.Invoke(show);
    }

    /// <summary>
    /// After any status change. A newly missing step shows the window without taking focus (not
    /// while settling). When the last step is done the window turns into the place to try a
    /// dictation and comes to the front without the keyboard, which may be in use in another app;
    /// a window that only opened by itself for a returning user, untouched, closes instead.
    /// </summary>
    public Show StatusChanged(SetupCheck setup)
    {
        var show = Show.No;
        if (setup.NeedsWindow && !_needsSetup && !_dismissed && !Settling)
        {
            show = Show.WithoutFocus;
            // Already open (asked for, or the first run): it stays what it was.
            if (_opener == Opener.None) OpenedByItself();
        }
        if (setup.IsComplete && !_complete)
        {
            _finished = true;
            // FrontIfOpen does nothing to a closed window; the shell checks.
            show = _opener == Opener.Itself && !_touched ? Show.Close : Show.FrontIfOpen;
        }
        _needsSetup = setup.NeedsWindow;
        _complete = setup.IsComplete;
        return show;
    }

    private void OpenedByItself()
    {
        // Only a user who finished setup before gets a window that leaves by itself; during a
        // first-time setup the user always closes it.
        _opener = _finished ? Opener.Itself : Opener.FirstRun;
        _touched = false;
    }

    /// <summary>
    /// The user asked (menu, a clicked message, starting the app again): always shown, and only
    /// the user closes it. Starting it again goes where the user is needed: setup while something
    /// is missing, Settings otherwise.
    /// </summary>
    public void Requested()
    {
        _dismissed = false;
        _opener = Opener.User;
    }

    /// <summary>The user clicked or typed in the window, or the try field holds text: it stays until they close it.</summary>
    public void Touched()
    {
        if (_opener != Opener.None) _touched = true;
    }

    /// <summary>The window closed. <paramref name="stillNeeded"/>: a step is still missing, so it was dismissed.</summary>
    public void Closed(bool stillNeeded)
    {
        if (stillNeeded) _dismissed = true;
        _opener = Opener.None;
        _touched = false;
    }

    /// <summary>Quitting: the settle time ends without a decision.</summary>
    public void Stop()
    {
        _settle?.Cancel();
        Settling = false;
    }
}
