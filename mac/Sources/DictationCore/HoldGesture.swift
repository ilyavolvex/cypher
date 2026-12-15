import Foundation

/// Press and release logic of the hold-to-talk hotkey, free of any event source so it can be tested.
public struct HoldGesture: Sendable {
    public enum Action: Equatable, Sendable {
        case none
        case start
        case finish(duration: TimeInterval)
        case cancel
    }

    /// Presses shorter than this need clear speech to count, so a stray tap does nothing.
    public static let shortPress: TimeInterval = 0.3

    /// How long the key must stay down before the start click and the pill, which come
    /// together. A stray tap and a quick chord end sooner and so make no sound and show nothing.
    /// Recording itself starts at key down, so nothing said during this wait is lost.
    ///
    /// A chord can still come after this point (fn, then an arrow a quarter second later). The
    /// click is not held back for it: a click tied tightly to every key press matters more than
    /// an occasional click on a slow chord. Such a chord is cancelled silently instead (see
    /// `otherKey`).
    public static let announceAfter: TimeInterval = 0.15

    /// What a hold shows and plays after it has lasted `elapsed` seconds, if no other key came.
    public enum Feedback: Equatable, Sendable {
        case nothing
        case pillAndClick
    }

    public static func feedback(after elapsed: TimeInterval) -> Feedback {
        elapsed < announceAfter ? .nothing : .pillAndClick
    }

    private var pressedAt: TimeInterval?

    public init() {}

    public var isHeld: Bool { pressedAt != nil }

    public mutating func keyDown(at time: TimeInterval) -> Action {
        // Auto-repeat sends more key downs while held; only the first one counts.
        guard pressedAt == nil else { return .none }
        pressedAt = time
        return .start
    }

    public mutating func keyUp(at time: TimeInterval) -> Action {
        guard let start = pressedAt else { return .none }
        pressedAt = nil
        return .finish(duration: max(0, time - start))
    }

    public mutating func escape() -> Action {
        guard pressedAt != nil else { return .none }
        pressedAt = nil
        return .cancel
    }

    /// How long after key down another key still means "this was a keyboard shortcut". Fn plus an
    /// arrow, or Option plus a letter, is pressed as one movement, well inside half a second.
    public static let chordWindow: TimeInterval = 0.5

    /// Another key went down while the hotkey is held. Early in the hold that is a chord (typing
    /// or a shortcut, not dictation) and the recording is dropped silently: before
    /// `announceAfter` nothing was shown or played; after it, the pill goes at once without its
    /// fade, no stop click plays and nothing is transcribed or pasted. Later it is a
    /// key brushed in the middle of a long dictation, which must not throw the recording away:
    /// it is ignored and only Escape cancels.
    public mutating func otherKey(at time: TimeInterval) -> Action {
        guard let start = pressedAt, time - start < Self.chordWindow else { return .none }
        pressedAt = nil
        return .cancel
    }

    /// Whether a finished recording is worth transcribing. A quick tap must contain real speech
    /// (a key click is a few milliseconds of sound); a longer hold needs only a little.
    public static func shouldTranscribe(duration: TimeInterval, voicedDuration: TimeInterval) -> Bool {
        voicedDuration >= (duration < shortPress ? 0.15 : 0.1)
    }
}
