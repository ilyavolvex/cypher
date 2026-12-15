/// Which microphone a dictation records from.
///
/// "Automatic" (no explicit choice) always means the system default input, Bluetooth included:
/// someone wearing AirPods expects the AirPods microphone. An explicit choice is used as
/// chosen while it is connected; when it is unplugged the system default stands in, so a
/// dictation never fails just because a device went away.
public enum MicrophonePolicy {
    public static func choose(preferredUID: String?, connectedUIDs: [String], systemDefaultUID: String?) -> String? {
        if let preferredUID, connectedUIDs.contains(preferredUID) { return preferredUID }
        if let systemDefaultUID, connectedUIDs.contains(systemDefaultUID) { return systemDefaultUID }
        return connectedUIDs.first
    }
}

/// When a dictation is announced to the user (start click and pill).
///
/// Opening a microphone can take a moment (a Bluetooth headset has to switch to its headset
/// profile first). Audio from before the hardware runs is lost, so the click and the pill wait for
/// the first real audio: whatever is said after the click is captured. On a built-in microphone
/// that wait is a few tens of milliseconds, so it feels immediate.
public struct StartGate: Sendable, Equatable {
    /// How long to wait for audio before telling the user the microphone did not start.
    public static let timeout: Double = 3

    public enum Phase: Sendable, Equatable {
        case idle
        case waiting(since: Double)
        case listening
    }

    public enum End: Sendable, Equatable {
        /// The user heard the click: transcribe what was recorded.
        case finish
        /// Audio never arrived, so nothing was promised and nothing is kept.
        case discard
    }

    public private(set) var phase: Phase = .idle

    public init() {}

    /// Key down: the microphone is being opened.
    public mutating func begin(at time: Double) {
        phase = .waiting(since: time)
    }

    /// The first real audio arrived. True exactly once per dictation: the moment to click.
    public mutating func audioFlowing() -> Bool {
        guard case .waiting = phase else { return false }
        phase = .listening
        return true
    }

    /// True while still waiting for audio after the timeout.
    public func timedOut(at time: Double) -> Bool {
        guard case .waiting(let since) = phase else { return false }
        return time - since >= Self.timeout
    }

    /// Key up, cancel or quit.
    public mutating func end() -> End {
        defer { phase = .idle }
        return phase == .listening ? .finish : .discard
    }
}
