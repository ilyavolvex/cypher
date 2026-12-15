// Test list, written before the code. One row per situation: the facts read from the system and
// whether the take counts as a password context (no paste, no History, no live text).
// - flag off, nothing secure focused: not a password context
// - a focused secure text field is a password context whatever else is true (flag off, stale
//   holder, background holder)
// - a focused element that was read and is not a secure text field is not a password context,
//   even when the holder is the front app, unknown, or a system process; the holder rules below
//   only apply when the focused element could not be read
// - flag on, no holder PID reported at all: password context (the holder cannot be determined)
// - flag on, holder PID is not a running process: stale flag, not a password context
// - flag on, holder is a system authentication process (SecurityAgent, loginwindow, coreauthd,
//   the screen saver): password context, also when it is not the frontmost app
// - flag on, frontmost app unknown: password context
// - flag on, holder is the frontmost app itself: password context
// - flag on, holder is a helper whose parent chain reaches the frontmost app: password context
// - flag on, holder is a helper whose executable lies inside the frontmost app's bundle:
//   password context
// - flag on, holder is a different, running, non-frontmost app: not a password context
// - the system authentication list holds the names it is meant to

import Testing
@testable import DictationCore

struct SecureInputTests {
    struct Row: Sendable, CustomTestStringConvertible {
        let name: String
        let facts: SecureInput.Facts
        let expected: SecureInput.Verdict
        var testDescription: String { "\(name) -> \(expected)" }
    }

    static let front: Int32 = 1283

    /// The flag on and held by a running background app; each row changes what it needs.
    static func held(by pid: Int32? = 89480, running: Bool = true, name: String? = "Google Chrome",
                     lineage: [Int32] = [89480, 1], inFrontBundle: Bool = false, front: Int32? = front,
                     focus: SecureInput.Focus = .unreadable) -> SecureInput.Facts {
        SecureInput.Facts(flagOn: true, focus: focus, holderPID: pid, holderRunning: running,
                          holderName: name, holderLineage: lineage, holderInFrontBundle: inFrontBundle,
                          frontmostPID: front)
    }

    static let table: [Row] = [
        Row(name: "flag off",
            facts: SecureInput.Facts(flagOn: false, focus: .unreadable, holderPID: nil, holderRunning: false,
                                     holderName: nil, holderLineage: [], holderInFrontBundle: false, frontmostPID: front),
            expected: .off),
        Row(name: "flag off, plain field focused",
            facts: SecureInput.Facts(flagOn: false, focus: .notSecure, holderPID: nil, holderRunning: false,
                                     holderName: nil, holderLineage: [], holderInFrontBundle: false, frontmostPID: front),
            expected: .off),
        Row(name: "flag off, secure field focused",
            facts: SecureInput.Facts(flagOn: false, focus: .secure, holderPID: nil, holderRunning: false,
                                     holderName: nil, holderLineage: [], holderInFrontBundle: false, frontmostPID: front),
            expected: .secureField),
        Row(name: "no holder reported", facts: held(by: nil, running: false, name: nil, lineage: []), expected: .noHolder),
        Row(name: "holder gone", facts: held(running: false, name: nil, lineage: []), expected: .stale),
        Row(name: "holder gone, secure field focused", facts: held(running: false, name: nil, lineage: [], focus: .secure),
            expected: .secureField),
        Row(name: "SecurityAgent in the background", facts: held(by: 700, name: "SecurityAgent", lineage: [700, 1]),
            expected: .systemAuthentication),
        Row(name: "loginwindow", facts: held(by: 400, name: "loginwindow", lineage: [400, 1]), expected: .systemAuthentication),
        Row(name: "coreauthd", facts: held(by: 401, name: "coreauthd", lineage: [401, 1]), expected: .systemAuthentication),
        Row(name: "screen saver", facts: held(by: 402, name: "ScreenSaverEngine", lineage: [402, 1]),
            expected: .systemAuthentication),
        Row(name: "front app unknown", facts: held(front: nil), expected: .frontmostUnknown),
        Row(name: "holder is the front app", facts: held(by: front, name: "Code", lineage: [front, 1]), expected: .frontmostApp),
        Row(name: "holder is a child of the front app", facts: held(by: 5000, name: "Code Helper", lineage: [5000, front, 1]),
            expected: .frontmostApp),
        Row(name: "holder lives in the front app's bundle", facts: held(by: 5001, name: "Google Chrome Helper",
                                                                        lineage: [5001, 1], inFrontBundle: true),
            expected: .frontmostApp),
        Row(name: "background app holds it", facts: held(), expected: .backgroundApp),
        Row(name: "background app, secure field focused in front", facts: held(focus: .secure), expected: .secureField),
        Row(name: "front app holds it, secure field focused", facts: held(by: front, name: "Code", lineage: [front, 1], focus: .secure),
            expected: .secureField),
        Row(name: "front app holds it, plain field focused",
            facts: held(by: front, name: "Code", lineage: [front, 1], focus: .notSecure), expected: .focusedNotSecure),
        Row(name: "front helper holds it, plain field focused",
            facts: held(by: 5001, name: "Google Chrome Helper", lineage: [5001, 1], inFrontBundle: true, focus: .notSecure),
            expected: .focusedNotSecure),
        Row(name: "no holder reported, plain field focused",
            facts: held(by: nil, running: false, name: nil, lineage: [], focus: .notSecure), expected: .focusedNotSecure),
        Row(name: "SecurityAgent, plain field focused",
            facts: held(by: 700, name: "SecurityAgent", lineage: [700, 1], focus: .notSecure), expected: .focusedNotSecure),
        Row(name: "background app, plain field focused", facts: held(focus: .notSecure), expected: .focusedNotSecure),
        Row(name: "holder gone, plain field focused", facts: held(running: false, name: nil, lineage: [], focus: .notSecure),
            expected: .focusedNotSecure),
    ]

    @Test(arguments: table) func verdict(_ row: Row) {
        #expect(SecureInput.decide(row.facts) == row.expected)
    }

    @Test func passwordContextFollowsTheVerdict() {
        let password: [SecureInput.Verdict] = [.secureField, .noHolder, .systemAuthentication, .frontmostUnknown, .frontmostApp]
        let free: [SecureInput.Verdict] = [.off, .focusedNotSecure, .stale, .backgroundApp]
        for verdict in password { #expect(verdict.isPasswordContext, "\(verdict)") }
        for verdict in free { #expect(!verdict.isPasswordContext, "\(verdict)") }
    }

    @Test func authenticationProcesses() {
        for name in ["SecurityAgent", "loginwindow", "coreauthd", "coreautha", "authorizationhost", "ScreenSaverEngine"] {
            #expect(SecureInput.authenticationProcesses.contains(name), "\(name)")
        }
        #expect(!SecureInput.authenticationProcesses.contains("Google Chrome"))
    }
}
