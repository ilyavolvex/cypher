// Test list, written before the code:
// - returning user, everything done at launch: nothing happens
// - returning user, a step missing in the settling period (accessibility broken, microphone not
//   asked, Globe key conflict, model downloading or failed): wait, at every second up to the end
// - returning user, the same step still missing once the period is over: open
// - returning user, the step resolves during the period: nothing, the window never opens
// - returning user, only the model loading from disk: nothing, also after the period
// - returning user, window opened by itself and every step done: close
// - returning user, window opened by itself, missing step resolved but model still loading: stays
// - returning user, window the user asked for: never closed by the rule, also when complete
// - returning user, window dismissed by hand: not reopened after the period
// - first-time user: opens at once when something is missing, also at second 0; not again while
//   it stays missing (edge, as before); not when dismissed; never closes by itself when complete
// - settling period: only for a returning user, and only up to `settlingPeriod` (the menu bar
//   icon hides "needs attention" while it lasts; a first-time user's icon shows at once)
// - launch report: lists the steps not done at the first look, when each changed, the window
//   events, "window not opened" when there were none, and the raw readings
// - launch report: a step that goes missing after the first look (the model reporting a
//   download) is in the timeline

import Testing
@testable import DictationCore

struct LaunchSetupTests {
    private func check(mic: SetupCheck.Permission = .granted, trusted: Bool = true, tap: Bool = true,
                       model: SetupCheck.ModelStatus = .ready, globe: SetupCheck.Globe = .notInvolved) -> SetupCheck {
        SetupCheck(microphone: mic, accessibilityTrusted: trusted, eventTapWorks: tap,
                   accessibilityWaitedLong: false, model: model, globe: globe)
    }

    private func action(returning: Bool = true, at seconds: Double = 0, _ setup: SetupCheck,
                        neededBefore: Bool = false, open: Bool = false, byItself: Bool = false,
                        dismissed: Bool = false) -> LaunchSetup.Action {
        LaunchSetup.action(.init(returningUser: returning, secondsSinceLaunch: seconds, setup: setup,
                                 neededBefore: neededBefore, windowOpen: open, openedByItself: byItself,
                                 dismissed: dismissed))
    }

    private var missing: [SetupCheck] {
        [check(tap: false), check(trusted: false, tap: false), check(mic: .notAsked), check(mic: .denied),
         check(globe: .conflict), check(model: .downloading(1)), check(model: .failed(offline: true))]
    }

    @Test func returningAllDone() {
        #expect(action(check()) == .none)
        #expect(action(at: 30, check()) == .none)
    }

    @Test func returningWaitsThenOpens() {
        for setup in missing {
            for t in [0.0, 0.5, 5, 19.9] { #expect(action(at: t, setup) == .wait, "\(setup.steps) at \(t)") }
            #expect(action(at: LaunchSetup.settlingPeriod, setup) == .open)
            #expect(action(at: 120, setup) == .open)
        }
    }

    @Test func returningResolvedInTime() {
        #expect(action(at: 3, check(tap: false)) == .wait)
        #expect(action(at: 4, check()) == .none)
        #expect(action(at: 25, check()) == .none)
    }

    @Test func returningModelLoadingIsQuiet() {
        #expect(action(at: 0, check(model: .loading)) == .none)
        #expect(action(at: 90, check(model: .loading)) == .none)
    }

    @Test func returningClosesWhatItOpened() {
        #expect(action(at: 30, check(), open: true, byItself: true) == .close)
        #expect(action(at: 30, check(model: .loading), open: true, byItself: true) == .none)
        #expect(action(at: 30, check(tap: false), open: true, byItself: true) == .none)
    }

    @Test func returningKeepsWhatTheUserOpened() {
        #expect(action(at: 5, check(), open: true, byItself: false) == .none)
        #expect(action(at: 5, check(tap: false), open: true, byItself: false) == .none)
    }

    @Test func returningDismissedStaysAway() {
        #expect(action(at: 30, check(mic: .denied), dismissed: true) == .none)
    }

    @Test func firstTimeAsBefore() {
        for setup in missing {
            #expect(action(returning: false, at: 0, setup) == .open)
            #expect(action(returning: false, at: 5, setup, neededBefore: true, open: true) == .none)
            #expect(action(returning: false, at: 5, setup, dismissed: true) == .none)
        }
        #expect(action(returning: false, check(model: .loading)) == .none)
        // The try-it page stays: a first setup's window never closes by itself.
        #expect(action(returning: false, at: 40, check(), open: true, byItself: true) == .none)
    }

    @Test func settlingPeriod() {
        #expect(LaunchSetup.isSettling(returningUser: true, secondsSinceLaunch: 2))
        #expect(!LaunchSetup.isSettling(returningUser: true, secondsSinceLaunch: 20))
        #expect(!LaunchSetup.isSettling(returningUser: false, secondsSinceLaunch: 0))
    }

    @Test func reportLine() {
        var report = LaunchReport(first: check(tap: false, model: .loading), returningUser: true)
        report.update(check(model: .loading), at: 3.24)
        report.update(check(model: .loading), at: 3.5)
        report.update(check(), at: 41)
        let line = report.line(extra: "tap created no")
        #expect(line == "launch: returning user | not done at first look: accessibility broken (trusted, tap not working), model loading"
                + " | accessibility granted at 3.2 s, model ready at 41.0 s | window not opened | tap created no")
    }

    @Test func reportWindowAndLateStep() {
        var report = LaunchReport(first: check(model: .loading), returningUser: false)
        report.update(check(model: .downloading(1)), at: 1)
        report.window("opened (model downloading 100%)", at: 1)
        report.update(check(model: .ready), at: 9)
        let line = report.line(extra: "")
        #expect(line == "launch: first-time setup | not done at first look: model loading"
                + " | model downloading 100% at 1.0 s, window opened (model downloading 100%) at 1.0 s, model ready at 9.0 s")
    }

    @Test func reportNothingMissing() {
        #expect(LaunchReport(first: check(), returningUser: true).line(extra: "")
                == "launch: returning user | not done at first look: none | no changes | window not opened")
    }
}
