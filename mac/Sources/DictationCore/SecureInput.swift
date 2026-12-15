/// Whether a take happens in a password context: nothing saved to History, no kept debug audio,
/// no live text. The paste itself does not ask (see Paster).
///
/// macOS secure input is one flag for the whole session. Any app can leave it on in the
/// background (a browser with a focused password field, Terminal's Secure Keyboard Entry, a
/// password manager), and a holder that quit can leave it behind. Treating the bare flag as
/// "password field in front" refused every paste while the user typed somewhere else entirely.
/// The focused element decides first: a password field always counts, a field that was read and
/// is not one never does (the window server can name the front app as holder while the user types
/// into a plain editor). Only when the focused element cannot be read does the holder decide: the
/// flag counts when the app the user is typing into holds it, or the holder is the system asking
/// for a password, or nobody can say who holds it. When in doubt it counts: the privacy promise
/// wins over convenience.
public enum SecureInput {
    /// What Accessibility says about the focused element.
    public enum Focus: Sendable, Equatable {
        /// The AXSecureTextField subrole: a password field.
        case secure
        /// Read, and not a password field.
        case notSecure
        /// No focused element, no answer in time, or no Accessibility.
        case unreadable
    }

    /// What the app read from the system at one moment.
    public struct Facts: Sendable, Equatable {
        /// IsSecureEventInputEnabled: some process has secure input on.
        public var flagOn: Bool
        public var focus: Focus
        /// The PID the window server names as the holder; nil when none is reported.
        public var holderPID: Int32?
        /// The holder PID belongs to a process that still exists.
        public var holderRunning: Bool
        /// The holder's executable name, when it is running.
        public var holderName: String?
        /// The holder's PID followed by its parent processes up to launchd.
        public var holderLineage: [Int32]
        /// The holder's executable lies inside the frontmost app's bundle (a helper process of it).
        public var holderInFrontBundle: Bool
        /// The app the user is typing into; nil when the system names none.
        public var frontmostPID: Int32?

        public init(flagOn: Bool, focus: Focus, holderPID: Int32?, holderRunning: Bool,
                    holderName: String?, holderLineage: [Int32], holderInFrontBundle: Bool, frontmostPID: Int32?) {
            self.flagOn = flagOn
            self.focus = focus
            self.holderPID = holderPID
            self.holderRunning = holderRunning
            self.holderName = holderName
            self.holderLineage = holderLineage
            self.holderInFrontBundle = holderInFrontBundle
            self.frontmostPID = frontmostPID
        }
    }

    /// The decision and why, so the timing log can say which rule applied.
    public enum Verdict: String, Sendable, Equatable {
        /// No secure input anywhere.
        case off = "off"
        /// The focused element is a password field.
        case secureField = "secure text field focused"
        /// The flag is on, but the focused element was read and is not a password field.
        case focusedNotSecure = "focused element is not a password field"
        /// The flag is on, the focused element unreadable, and no holder is reported.
        case noHolder = "holder unknown"
        /// The holder PID is not a running process: the flag was left behind.
        case stale = "stale, holder process gone"
        /// A login, unlock or authorization prompt holds it.
        case systemAuthentication = "system authentication"
        /// The flag is on and the front app cannot be read, so the holder cannot be ruled out.
        case frontmostUnknown = "front app unknown"
        /// The app the user is typing into, or one of its processes, holds it.
        case frontmostApp = "held by the front app"
        /// A different app in the background holds it; the user is typing elsewhere.
        case backgroundApp = "held by a background app"

        public var isPasswordContext: Bool {
            switch self {
            case .off, .focusedNotSecure, .stale, .backgroundApp: false
            case .secureField, .noHolder, .systemAuthentication, .frontmostUnknown, .frontmostApp: true
            }
        }
    }

    /// Processes that hold secure input for the system's own password prompts: authorization
    /// dialogs, the login and lock screen, Touch ID or password sheets, the screen saver's unlock.
    /// Their prompts can sit above an app without making it the frontmost one.
    public static let authenticationProcesses: Set<String> = [
        "SecurityAgent", "loginwindow", "coreauthd", "coreautha", "authorizationhost", "ScreenSaverEngine",
        "LocalAuthenticationRemoteService",
    ]

    public static func decide(_ facts: Facts) -> Verdict {
        if facts.focus == .secure { return .secureField }
        guard facts.flagOn else { return .off }
        if facts.focus == .notSecure { return .focusedNotSecure }
        // From here the focused element could not be read: the holder has to decide.
        guard let holder = facts.holderPID else { return .noHolder }
        // A holder that quit or crashed cannot be the app the user types into.
        guard facts.holderRunning else { return .stale }
        if let name = facts.holderName, authenticationProcesses.contains(name) { return .systemAuthentication }
        guard let front = facts.frontmostPID else { return .frontmostUnknown }
        if holder == front || facts.holderLineage.contains(front) || facts.holderInFrontBundle { return .frontmostApp }
        return .backgroundApp
    }
}
