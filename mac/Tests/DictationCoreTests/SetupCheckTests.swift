// Test list, written before the code:
// - everything in place: every step done, complete, no window, no attention
// - microphone never asked vs denied are told apart
// - Accessibility: needed, then "waited long" once the user asked a while ago and the app is still
//   not trusted; "broken" when trust is reported but the event tap cannot run
// - the speech model opens the window while downloading or after a failure, not while loading
//   from disk; but loading is not complete, so an open window stays on its list
// - only a failed download asks for attention, a running one does not
// - the Globe key step exists only when Fn is the shortcut and the system reacted to it; while in
//   conflict it is a required step that opens the window; once settled it stays listed as done
// - steps keep a fixed order: microphone, accessibility, Globe key, model

import Testing
@testable import DictationCore

struct SetupCheckTests {
    private func check(mic: SetupCheck.Permission = .granted, trusted: Bool = true, tap: Bool = true,
                       waitedLong: Bool = false, model: SetupCheck.ModelStatus = .ready,
                       globe: SetupCheck.Globe = .notInvolved) -> SetupCheck {
        SetupCheck(microphone: mic, accessibilityTrusted: trusted, eventTapWorks: tap,
                   accessibilityWaitedLong: waitedLong, model: model, globe: globe)
    }

    @Test func allInPlace() {
        let c = check()
        #expect(c.steps == [.microphone(.granted), .accessibility(.granted), .model(.ready)])
        #expect(c.remaining == 0)
        #expect(c.isComplete)
        #expect(!c.needsWindow)
        #expect(!c.needsAttention)
    }

    @Test func microphone() {
        #expect(check(mic: .notAsked).steps.first == .microphone(.notAsked))
        #expect(check(mic: .denied).steps.first == .microphone(.denied))
        #expect(check(mic: .denied).needsWindow)
        #expect(check(mic: .denied).needsAttention)
    }

    @Test func accessibilityStates() {
        #expect(check(trusted: false, tap: false).accessibility == .needed)
        #expect(check(trusted: false, tap: false, waitedLong: true).accessibility == .waitedLong)
        #expect(check(trusted: true, tap: false).accessibility == .broken)
        // A stale "waited long" flag never shows once the grant works.
        #expect(check(trusted: true, tap: true, waitedLong: true).accessibility == .granted)
        #expect(check(trusted: true, tap: false).needsWindow)
        #expect(check(trusted: false, tap: false).needsAttention)
    }

    @Test func modelLoadingIsQuietButNotComplete() {
        let loading = check(model: .loading)
        #expect(!loading.needsWindow)
        #expect(!loading.needsAttention)
        #expect(!loading.isComplete)
        #expect(loading.remaining == 1)
    }

    @Test func modelDownloadAndFailure() {
        let downloading = check(model: .downloading(0.4))
        #expect(downloading.needsWindow)
        #expect(!downloading.needsAttention)
        for offline in [true, false] {
            let failed = check(model: .failed(offline: offline))
            #expect(failed.needsWindow)
            #expect(failed.needsAttention)
        }
    }

    @Test func globeKeyIsARequiredStepWhileInConflict() {
        #expect(!check().steps.contains(.globeKey(done: false)))
        let conflict = check(globe: .conflict)
        #expect(conflict.steps.contains(.globeKey(done: false)))
        #expect(conflict.needsWindow)
        #expect(conflict.needsAttention)
        #expect(!conflict.isComplete)
        let settled = check(globe: .settled)
        #expect(settled.steps.contains(.globeKey(done: true)))
        #expect(!settled.needsWindow)
        #expect(settled.isComplete)
    }

    @Test func fixedOrder() {
        let c = check(mic: .denied, trusted: false, tap: false, model: .failed(offline: false), globe: .conflict)
        #expect(c.steps == [.microphone(.denied), .accessibility(.needed), .globeKey(done: false), .model(.failed(offline: false))])
        #expect(c.remaining == 4)
    }
}
