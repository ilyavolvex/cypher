using Cypher.Logic.Input;

namespace Cypher.Logic.Interfaces;

/// <summary>What the hold key did, as the dictation flow sees it.</summary>
public enum HotkeyEvent
{
    /// <summary>The shortcut went down (a fresh press, never a repeat).</summary>
    Down,
    /// <summary>The shortcut went up after a reported <see cref="Down"/>.</summary>
    Up,
    /// <summary>Escape during a hold. The hold is over and the Escape was swallowed.</summary>
    Escape,
    /// <summary>Another key or modifier went down during a hold: a chord or a brushed key.</summary>
    OtherKey,
    /// <summary>
    /// Another key went down after a release of the shortcut and before its next press, so the
    /// release no longer counts as a clean tap. Reported at most once per release, never swallowed.
    /// Mac: <c>HotkeyMonitor.Event.keyBetween</c>.
    /// </summary>
    KeyBetween,
}

/// <summary>
/// The global hold key. Mac counterpart: <c>HotkeyMonitor.swift</c> (Core Graphics event tap).
/// On Windows: a <c>WH_KEYBOARD_LL</c> hook on its own thread that feeds <c>HotkeyMatcher</c>.
/// </summary>
/// <remarks>
/// Threading: every member is called on the controller's thread (the WPF dispatcher thread in
/// the app, the test thread in tests). <see cref="Event"/> is raised on that same thread; the
/// adapter marshals from its hook thread, which must never wait on the controller.
/// The Mac's twice-a-second <c>checkHeldKey</c> is not here: on Windows the adapter polls
/// <c>GetAsyncKeyState</c> during a hold itself and reports a lost release as <see cref="HotkeyEvent.Up"/>.
/// </remarks>
public interface IHotkeySource
{
    /// <summary>The hold shortcut (Mac: <c>hotkey</c>). Setting it takes effect with the next key event.</summary>
    Shortcut Shortcut { get; set; }

    /// <summary>Raised for each press, release, Escape, chord key and key between taps, on the controller's thread.</summary>
    event Action<HotkeyEvent>? Event;

    /// <summary>Installs the hook. False when Windows refused it. Calling it again while running returns true.</summary>
    bool Start();

    /// <summary>Removes the hook. A hold in progress ends with <see cref="HotkeyEvent.Up"/>, so what was said is still transcribed.</summary>
    void Stop();

    /// <summary>The hook is installed.</summary>
    bool IsRunning { get; }

    /// <summary>The shortcut is down right now, as far as the events say.</summary>
    bool IsHolding { get; }

    /// <summary>True while the shortcut recorder in Settings listens: no events, nothing swallowed.</summary>
    bool IsPaused { get; set; }

    /// <summary>
    /// True while a take runs locked hands free (double-tap) with no key held: Escape is then
    /// reported as <see cref="HotkeyEvent.Escape"/> and swallowed, as during a hold. The source
    /// clears it itself on that Escape; the flow sets it false when the take ends. The default
    /// does nothing, for sources without a lock (test fakes).
    /// </summary>
    bool Locked { set { } }

    /// <summary>
    /// Forgets the current hold without an event, when the flow ends a recording on its own (the
    /// length cap, a chord, a microphone that never started). The real release then does nothing.
    /// </summary>
    void EndHold();
}
