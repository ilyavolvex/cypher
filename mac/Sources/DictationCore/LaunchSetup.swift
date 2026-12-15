import Foundation

/// When the setup window opens or closes by itself.
///
/// A returning user (setup finished in an earlier run) gets a quiet start. Right after login the
/// Mac can be busy for minutes, and a step can read as not done for a moment before it settles
/// (a keyboard tap that is not up yet, a permission read early). So for them a step that is not
/// done only opens the window once launch has had `settlingPeriod` to sort itself out, and a
/// window that opened by itself goes away again once every step is done: the try-it page is for
/// a first setup or a window the user asked for.
///
/// A first-time user gets the window the moment something is missing, as before.
public enum LaunchSetup {
    /// How long after launch a returning user's missing step may still resolve on its own.
    public static let settlingPeriod: TimeInterval = 20

    public enum Action: Equatable, Sendable {
        case none
        /// A step is missing, but launch is still settling: look again later.
        case wait
        case open
        /// The window opened by itself and every step is done now.
        case close
    }

    public struct Situation: Sendable {
        /// Setup was finished in an earlier run.
        public var returningUser: Bool
        public var secondsSinceLaunch: TimeInterval
        public var setup: SetupCheck
        /// `setup.needsWindow` at the previous look (false at launch). A first-time user's window
        /// opens when something goes missing, not again on every later change.
        public var neededBefore: Bool
        public var windowOpen: Bool
        /// The window on screen was opened by this rule, not by the user.
        public var openedByItself: Bool
        /// The user closed the window while something was missing; it stays away until asked for.
        public var dismissed: Bool

        public init(returningUser: Bool, secondsSinceLaunch: TimeInterval, setup: SetupCheck, neededBefore: Bool,
                    windowOpen: Bool, openedByItself: Bool, dismissed: Bool) {
            self.returningUser = returningUser
            self.secondsSinceLaunch = secondsSinceLaunch
            self.setup = setup
            self.neededBefore = neededBefore
            self.windowOpen = windowOpen
            self.openedByItself = openedByItself
            self.dismissed = dismissed
        }
    }

    public static func action(_ s: Situation) -> Action {
        guard s.returningUser else {
            return s.setup.needsWindow && !s.neededBefore && !s.dismissed ? .open : .none
        }
        if s.windowOpen { return s.openedByItself && s.setup.isComplete ? .close : .none }
        guard s.setup.needsWindow, !s.dismissed else { return .none }
        return isSettling(returningUser: true, secondsSinceLaunch: s.secondsSinceLaunch) ? .wait : .open
    }

    /// A returning user's launch is still settling: the window waits, and the menu bar icon does
    /// not show "needs attention" for a state that may resolve by itself.
    public static func isSettling(returningUser: Bool, secondsSinceLaunch: TimeInterval) -> Bool {
        returningUser && secondsSinceLaunch < settlingPeriod
    }
}

/// One timing log line about launch: which steps were not done at the first look, when each one
/// changed after that, and what the window did. A restart cannot be reproduced on demand, so
/// this line is how the cause of a window at login is read off the next real one.
public struct LaunchReport: Sendable {
    private let returningUser: Bool
    private let first: [String]
    private var last: [String: String]
    private var timeline: [String] = []

    public init(first setup: SetupCheck, returningUser: Bool) {
        self.returningUser = returningUser
        self.first = setup.steps.filter { !$0.isDone }.map { "\($0.name) \($0.state)" }
        last = Dictionary(uniqueKeysWithValues: setup.steps.map { ($0.name, $0.state) })
    }

    /// Notes every step whose state differs from the previous look.
    public mutating func update(_ setup: SetupCheck, at seconds: TimeInterval) {
        for step in setup.steps where last[step.name] != step.state {
            last[step.name] = step.state
            timeline.append("\(step.name) \(step.state) at \(Self.format(seconds))")
        }
    }

    public mutating func window(_ event: String, at seconds: TimeInterval) {
        timeline.append("window \(event) at \(Self.format(seconds))")
    }

    /// `extra`: raw readings the step states do not show (whether the tap exists, the Globe
    /// setting as stored), so a wrong first look can be traced to its source.
    public func line(extra: String) -> String {
        var line = "launch: " + (returningUser ? "returning user" : "first-time setup")
        line += " | not done at first look: " + (first.isEmpty ? "none" : first.joined(separator: ", "))
        line += " | " + (timeline.isEmpty ? "no changes" : timeline.joined(separator: ", "))
        if !timeline.contains(where: { $0.hasPrefix("window") }) { line += " | window not opened" }
        if !extra.isEmpty { line += " | " + extra }
        return line
    }

    static func format(_ seconds: TimeInterval) -> String { String(format: "%.1f s", seconds) }
}

extension SetupCheck.Step {
    /// The step's name for the log.
    public var name: String {
        switch self {
        case .microphone: "microphone"
        case .accessibility: "accessibility"
        case .globeKey: "globe key"
        case .model: "model"
        }
    }

    /// The step's state for the log, in plain words.
    public var state: String {
        switch self {
        case .microphone(let p): switch p { case .granted: "granted"; case .notAsked: "not asked"; case .denied: "denied" }
        case .accessibility(let a): switch a { case .granted: "granted"; case .needed: "needed"; case .waitedLong: "waited long"; case .broken: "broken (trusted, tap not working)" }
        case .globeKey(let done): done ? "settled" : "conflict"
        case .model(let m):
            switch m {
            case .ready: "ready"
            case .loading: "loading"
            case .downloading(let f): "downloading \(Int(f * 100))%"
            case .failed(let offline): offline ? "failed offline" : "failed"
            }
        }
    }
}
