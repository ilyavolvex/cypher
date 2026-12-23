using Cypher.Logic.Interfaces;

namespace Cypher.Logic.Input;

/// <summary>What the matcher made of one key event.</summary>
/// <param name="Event">What the dictation flow hears, if anything.</param>
/// <param name="Swallow">The hook returns nonzero: no app sees this event.</param>
/// <param name="MaskMenu">Send <see cref="SyntheticInput.MenuMaskKey"/> now, while Alt is down, so its release opens no menu bar.</param>
/// <param name="Capture">What the shortcut recorder made of the event, while it listens.</param>
public readonly record struct HotkeyMatch(HotkeyEvent? Event = null, bool Swallow = false, bool MaskMenu = false, CaptureOutcome? Capture = null);

/// <summary>The end of one key press in the shortcut recorder.</summary>
public abstract record CaptureOutcome
{
    private CaptureOutcome() { }
    /// <summary>The new shortcut. The recorder has stopped listening.</summary>
    public sealed record Accepted(Shortcut Shortcut) : CaptureOutcome;
    /// <summary>The key is turned down with this line; the recorder keeps listening.</summary>
    public sealed record Refused(string Reason) : CaptureOutcome;
    /// <summary>Escape: the recorder stopped without a change.</summary>
    public sealed record Cancelled : CaptureOutcome;
}

/// <summary>
/// Turns raw low-level hook events into the hold key's down, up, Escape and other-key events,
/// and decides which events to swallow. Mac counterpart: <c>HotkeyMonitor.handle</c> plus the
/// recorder's key handling in <c>HotkeyRecorder</c>.
/// </summary>
/// <remarks>
/// Not thread safe: the Windows side calls every member under one lock (hook thread, poll
/// timer, controller thread).
///
/// The hook has no modifier flags and no repeat flag, so the matcher keeps its own set of keys
/// that are down. A release can be missed (sleep, the secure desktop of Ctrl+Alt+Del, a hook
/// that Windows removed for a moment), so every "down" in that set is confirmed with
/// <see cref="physicallyDown"/> when one is given. In the hook callback that reads the state
/// from before the event being handled (documented for LowLevelKeyboardProc), which is exactly
/// what a repeat check needs: a down for a key that was already down is a repeat.
/// </remarks>
public sealed class HotkeyMatcher(Shortcut shortcut, Func<int, bool>? physicallyDown = null)
{
    private readonly HashSet<int> down = [];
    /// <summary>Keys whose down was swallowed; their up is swallowed too, so no app sees half a key press.</summary>
    private readonly HashSet<int> swallowed = [];
    private bool altGrCtrlDown;
    private bool held;
    /// <summary>
    /// The shortcut was released and no key went down since: the next other key is reported as
    /// <see cref="HotkeyEvent.KeyBetween"/>. Mac: <c>releasedAt</c>. No gap timing here; the flow's
    /// <c>DoubleTap</c> only cares while its own gap is open.
    /// </summary>
    private bool released;
    private bool capturing;
    /// <summary>Recorder: a modifier pressed with no other modifier down, waiting for its release.</summary>
    private int? pendingModifier;

    public Shortcut Shortcut { get; set; } = shortcut;

    /// <summary>The shortcut is down right now, as far as the events say.</summary>
    public bool IsHolding => held;

    /// <summary>
    /// A take runs locked hands free (double-tap). With no hold, Escape is still the flow's: it
    /// is reported and swallowed, and clears this. Other keys stay the user's, as without a take.
    /// </summary>
    public bool Locked { get; set; }

    /// <summary>The recorder listens: no hold events. Mac: <c>isPaused</c>.</summary>
    public bool IsPaused { get; set; }

    public bool IsCapturing => capturing;

    /// <summary>Starts listening for a new shortcut. Every key the user presses meanwhile is swallowed.</summary>
    public void BeginCapture()
    {
        capturing = true;
        pendingModifier = null;
    }

    public void EndCapture()
    {
        capturing = false;
        pendingModifier = null;
    }

    /// <summary>Forgets the current hold without an event (the length cap, a chord). The key's real release then does nothing.</summary>
    public void EndHold() => held = false;

    /// <summary>
    /// Forgets which keys are down, after the hook was installed again (resume from sleep): any
    /// release in between was not seen. A hold stays; <see cref="CheckHeldKey"/> ends it if its key is up.
    /// </summary>
    public void ForgetKeys()
    {
        down.Clear();
        swallowed.Clear();
        altGrCtrlDown = false;
    }

    /// <summary>
    /// The 500 ms poll during a hold: a hold whose key is no longer physically down ends as if
    /// released, because its up event was lost. Returns <see cref="HotkeyEvent.Up"/> then.
    /// Only for modifier-only shortcuts: a normal-key shortcut is swallowed, so the system's key
    /// state never sees it down and the poll would end every such hold. Those rely on the
    /// events and the length cap, as every hold does on the Mac.
    /// </summary>
    public HotkeyEvent? CheckHeldKey()
    {
        if (!held || !Shortcut.IsModifierOnly || physicallyDown is null || physicallyDown(Shortcut.Key)) return null;
        held = false;
        down.Remove(Shortcut.Key);
        swallowed.Remove(Shortcut.Key);
        return HotkeyEvent.Up;
    }

    public HotkeyMatch Handle(KeyInput e)
    {
        // Our own paste, menu mask key and self-test keys: not the user pressing a key, and they
        // must not cancel a dictation that started meanwhile.
        if (e.IsOurs) return default;
        // The Ctrl that comes with AltGr is not a key the user pressed: it neither makes a chord
        // nor matches a Left Ctrl shortcut.
        if (e.IsAltGrCtrl)
        {
            altGrCtrlDown = !e.IsUp;
            return default;
        }

        var key = e.Key;
        if (e.IsUp)
        {
            down.Remove(key);
            var swallowUp = swallowed.Remove(key);
            if (capturing) return HandleCaptureUp(key) with { Swallow = swallowUp };
            if (IsPaused) return new HotkeyMatch(Swallow: swallowUp);
            if (held && key == Shortcut.Key)
            {
                held = false;
                released = true;
                return new HotkeyMatch(HotkeyEvent.Up, swallowUp);
            }
            return new HotkeyMatch(Swallow: swallowUp);
        }

        var repeat = IsDown(key);
        down.Add(key);
        var match = capturing ? HandleCaptureDown(key, repeat) : IsPaused ? default : HandleDown(key, repeat);
        // A down that reaches the app makes the app's key state "down", so its up must reach it too.
        if (match.Swallow) swallowed.Add(key); else swallowed.Remove(key);
        return match;
    }

    private HotkeyMatch HandleDown(int key, bool repeat)
    {
        if ((held || Locked) && key == Vk.Escape)
        {
            held = false;
            Locked = false;
            return new HotkeyMatch(HotkeyEvent.Escape, Swallow: true);
        }

        if (Shortcut.IsModifierOnly)
        {
            // Never swallowed: Right Ctrl must keep working as Ctrl in every app.
            if (key == Shortcut.Key)
            {
                if (repeat || held || OtherModifiersDown(key)) return default;
                held = true;
                released = false;
                return new HotkeyMatch(HotkeyEvent.Down, MaskMenu: Vk.IsAlt(key));
            }
            if (!held) return KeyBetween();
            // A held modifier repeats; only its first down is a key joining the hold.
            if (!(repeat && Vk.IsModifier(key))) return new HotkeyMatch(HotkeyEvent.OtherKey);
            return default;
        }

        // A normal key shortcut. Modifiers pressed during its hold are part of it, not a chord (as on the Mac).
        // Between taps they are not a key between either: the next press may need them.
        if (key != Shortcut.Key)
        {
            if (Vk.IsModifier(key)) return default;
            return held ? new HotkeyMatch(HotkeyEvent.OtherKey) : KeyBetween();
        }
        if (held) return new HotkeyMatch(Swallow: true); // repeat
        // The shortcut's key with other modifiers is another shortcut, so a key between too (as on the Mac).
        if (CurrentModifiers() != Shortcut.Modifiers) return KeyBetween();
        // A repeat of a key still down from a hold the flow ended itself (the length cap): only a
        // fresh press starts a dictation, else the cap would start a new take at once.
        if (repeat) return new HotkeyMatch(Swallow: true);
        held = true;
        released = false;
        return new HotkeyMatch(HotkeyEvent.Down, Swallow: true, MaskMenu: Shortcut.Modifiers.HasFlag(ShortcutModifiers.Alt));
    }

    /// <summary>
    /// A key went down with the shortcut up: reported once after a release, so a key typed between
    /// two taps keeps the second from locking a take. Only reported, never swallowed. A locked
    /// take keeps the release pending, as on the Mac.
    /// </summary>
    private HotkeyMatch KeyBetween()
    {
        if (Locked || !released) return default;
        released = false;
        return new HotkeyMatch(HotkeyEvent.KeyBetween);
    }

    private HotkeyMatch HandleCaptureDown(int key, bool repeat)
    {
        if (Vk.IsModifier(key))
        {
            // A modifier pressed and released alone becomes the shortcut.
            if (!repeat) pendingModifier = OtherModifiersDown(key) ? null : key;
            return new HotkeyMatch(Swallow: true);
        }
        pendingModifier = null;
        var mods = CurrentModifiers();
        if (key == Vk.Escape && mods == ShortcutModifiers.None)
        {
            EndCapture();
            return new HotkeyMatch(Swallow: true, Capture: new CaptureOutcome.Cancelled());
        }
        if (ShortcutRules.Refusal(key, mods) is { } reason)
            return new HotkeyMatch(Swallow: true, Capture: new CaptureOutcome.Refused(reason));
        EndCapture();
        return new HotkeyMatch(Swallow: true, Capture: new CaptureOutcome.Accepted(new Shortcut(key, mods)));
    }

    private HotkeyMatch HandleCaptureUp(int key)
    {
        if (pendingModifier != key) return default;
        pendingModifier = null;
        if (Vk.IsWin(key)) return new HotkeyMatch(Capture: new CaptureOutcome.Refused(ShortcutRules.Refusal(key, ShortcutModifiers.None)!));
        EndCapture();
        return new HotkeyMatch(Capture: new CaptureOutcome.Accepted(new Shortcut(key)));
    }

    /// <summary>
    /// Down by the events, and confirmed by the physical state. A key whose down we swallowed
    /// never reached the system's key state, so for it the events alone count.
    /// </summary>
    private bool IsDown(int key) => down.Contains(key) && (swallowed.Contains(key) || (physicallyDown?.Invoke(key) ?? true));

    /// <summary>
    /// Whether any modifier other than <paramref name="except"/> is down, such as Shift while
    /// pressing Right Ctrl: then the user is pressing a shortcut and the hold stays out of the way.
    /// </summary>
    private bool OtherModifiersDown(int except) =>
        down.Any(k => k != except && Vk.IsModifier(k) && IsDown(k));

    /// <summary>
    /// Ctrl, Alt, Shift and Win as they are down now. Right Alt held as AltGr types characters
    /// and is neither Alt nor Ctrl here, so AltGr+A never matches an Alt+A shortcut.
    /// </summary>
    private ShortcutModifiers CurrentModifiers()
    {
        var mods = ShortcutModifiers.None;
        if (IsDown(Vk.LControl) || IsDown(Vk.RControl)) mods |= ShortcutModifiers.Ctrl;
        if (IsDown(Vk.LMenu) || (IsDown(Vk.RMenu) && !altGrCtrlDown)) mods |= ShortcutModifiers.Alt;
        if (IsDown(Vk.LShift) || IsDown(Vk.RShift)) mods |= ShortcutModifiers.Shift;
        if (IsDown(Vk.LWin) || IsDown(Vk.RWin)) mods |= ShortcutModifiers.Win;
        return mods;
    }
}
