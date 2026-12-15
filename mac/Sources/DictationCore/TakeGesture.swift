import Foundation

/// The whole life of one take as the shortcut key drives it: the hold of `HoldGesture`, unchanged,
/// plus the hands-free lock. A clean tap, then a second press soon after that is released quickly
/// too, locks the take started by that second press: it keeps recording with no key held until a
/// clean press of the shortcut stops it, Escape cancels it, or the cap ends it.
///
/// Free of any event source and clock: every time is passed in, in seconds, so it can be tested.
/// Only key events of the shortcut, "another key went down" and Escape reach it; the app decides
/// what starting, finishing, cancelling and locking mean.
public struct TakeGesture: Sendable {
    public enum Action: Equatable, Sendable {
        case none
        case start
        case finish(duration: TimeInterval)
        case cancel
        /// The take started by this press keeps recording hands free.
        case lock

        init(_ hold: HoldGesture.Action) {
            switch hold {
            case .none: self = .none
            case .start: self = .start
            case .finish(let duration): self = .finish(duration: duration)
            case .cancel: self = .cancel
            }
        }
    }

    /// The first press counts as a tap when released within this, with no other key in between.
    public static let tapMax: TimeInterval = 0.25
    /// The second press must go down within this after the tap's release.
    public static let gapMax: TimeInterval = 0.4
    /// The second press locks when released within this; held longer it is an ordinary hold.
    public static let secondMax: TimeInterval = 0.3

    /// The hold logic of every take that is not locked, exactly as before the lock existed.
    private var hold = HoldGesture()
    /// When the shortcut went down, while it is down as far as the events say. Auto-repeat key
    /// downs arrive while this is set and are ignored.
    private var downAt: TimeInterval?
    /// No other key went down since this press began.
    private var clean = false
    /// This press followed a clean tap closely enough to be the second of a double-tap.
    private var second = false
    /// Release time of the last press, when it was a clean tap.
    private var tapUpAt: TimeInterval?
    /// Key down of the take in progress: the start of its audio, and what its duration counts from.
    private var takeStart: TimeInterval = 0
    /// During a locked take: another key went down while the shortcut was, so this press is a
    /// chord (for example fn with an arrow) and not a stop.
    private var lockChord = false

    public private(set) var isLocked = false

    public init() {}

    /// The shortcut is held for a hold take (not the stop press of a locked take).
    public var isHeld: Bool { hold.isHeld }

    public mutating func keyDown(at time: TimeInterval) -> Action {
        guard downAt == nil else { return .none }
        second = tapUpAt.map { time - $0 <= Self.gapMax } ?? false
        tapUpAt = nil
        downAt = time
        clean = true
        if isLocked {
            // The start of a stop press, or the shortcut key of a chord: the key up decides.
            lockChord = false
            return .none
        }
        let action = Action(hold.keyDown(at: time))
        if action == .start { takeStart = time }
        return action
    }

    public mutating func keyUp(at time: TimeInterval) -> Action {
        guard let down = downAt else { return .none }
        downAt = nil
        if isLocked {
            // Any press with no other key in it stops, however long it was held: it behaves like
            // the key up of a hold. A chord press leaves the take running.
            guard !lockChord else { return .none }
            forgetTaps()
            isLocked = false
            return .finish(duration: max(0, time - takeStart))
        }
        let held = time - down
        if second, clean, held <= Self.secondMax, hold.isHeld {
            _ = hold.keyUp(at: time)
            // A third quick press must not count as the start of another double-tap.
            forgetTaps()
            isLocked = true
            return .lock
        }
        second = false
        tapUpAt = clean && held <= Self.tapMax ? time : nil
        return Action(hold.keyUp(at: time))
    }

    public mutating func escape() -> Action {
        downAt = nil
        forgetTaps()
        if isLocked {
            isLocked = false
            return .cancel
        }
        return Action(hold.escape())
    }

    /// Another key went down while the shortcut was down (the monitor reports no other keys).
    public mutating func otherKey(at time: TimeInterval) -> Action {
        clean = false
        if isLocked {
            if downAt != nil { lockChord = true }
            return .none
        }
        let action = Action(hold.otherKey(at: time))
        // A chord ended the hold, and the monitor forgets the press too: its release never comes.
        if action == .cancel { downAt = nil }
        return action
    }

    /// Another key went down after the shortcut was released and before it went down again: the
    /// release is no longer a clean tap, so the next press cannot lock.
    public mutating func keyBetween() {
        tapUpAt = nil
    }

    /// The app ends the take on its own (the length cap, or the keyboard monitor going away):
    /// a locked take or a hold finishes as if released now. The monitor forgets the press, so a
    /// real release later does nothing.
    public mutating func end(at time: TimeInterval) -> Action {
        downAt = nil
        forgetTaps()
        if isLocked {
            isLocked = false
            return .finish(duration: max(0, time - takeStart))
        }
        return Action(hold.keyUp(at: time))
    }

    private mutating func forgetTaps() {
        tapUpAt = nil
        second = false
        clean = false
        lockChord = false
    }
}
