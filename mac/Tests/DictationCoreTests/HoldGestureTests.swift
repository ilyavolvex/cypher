// Test list, written before the code:
// - key down starts, key up finishes with the held duration
// - auto-repeat key downs while held do nothing
// - key up without a key down does nothing
// - Escape while held cancels, the following key up does nothing
// - another key early in the hold cancels (it was a chord)
// - another key later in the hold is ignored: the hold goes on and finishes normally
// - a short press with no speech is discarded, a short press with real speech is kept
// - a long press with no speech is discarded, a long press with speech is kept
// - a keyboard click (very short voiced burst) in a quick tap does not count as speech
// - feedback: nothing before the hold threshold, then the click and the pill together; a chord
//   before the threshold has shown nothing, a chord after it (up to the chord window) still
//   cancels, and the app ends that one silently

import Testing
@testable import DictationCore

struct HoldGestureTests {
    @Test func pressAndRelease() {
        var g = HoldGesture()
        #expect(g.keyDown(at: 10) == .start)
        #expect(g.keyUp(at: 12.5) == .finish(duration: 2.5))
        #expect(!g.isHeld)
    }

    @Test func repeatsIgnored() {
        var g = HoldGesture()
        _ = g.keyDown(at: 1)
        #expect(g.keyDown(at: 1.2) == .none)
        #expect(g.keyUp(at: 2) == .finish(duration: 1))
    }

    @Test func strayKeyUp() {
        var g = HoldGesture()
        #expect(g.keyUp(at: 3) == .none)
    }

    @Test func escapeCancels() {
        var g = HoldGesture()
        _ = g.keyDown(at: 0)
        #expect(g.escape() == .cancel)
        #expect(g.keyUp(at: 1) == .none)
        #expect(g.escape() == .none)
    }

    @Test func chordCancels() {
        var g = HoldGesture()
        _ = g.keyDown(at: 0)
        #expect(g.otherKey(at: 0.2) == .cancel)
        #expect(g.keyUp(at: 0.5) == .none)
        #expect(g.otherKey(at: 0.6) == .none)
    }

    @Test func laterKeyIsIgnored() {
        var g = HoldGesture()
        _ = g.keyDown(at: 10)
        #expect(g.otherKey(at: 10 + HoldGesture.chordWindow) == .none)
        #expect(g.otherKey(at: 70) == .none)
        #expect(g.isHeld)
        #expect(g.keyUp(at: 75) == .finish(duration: 65))
    }

    @Test func shortPressNeedsRealSpeech() {
        #expect(!HoldGesture.shouldTranscribe(duration: 0.2, voicedDuration: 0))
        #expect(!HoldGesture.shouldTranscribe(duration: 0.25, voicedDuration: 0.05)) // key click
        #expect(HoldGesture.shouldTranscribe(duration: 0.28, voicedDuration: 0.2))
    }

    @Test func longPressNeedsSomeSpeech() {
        #expect(!HoldGesture.shouldTranscribe(duration: 3, voicedDuration: 0))
        #expect(HoldGesture.shouldTranscribe(duration: 3, voicedDuration: 0.4))
    }

    @Test func clickAndPillTogetherAtTheThreshold() {
        #expect(HoldGesture.feedback(after: 0.1) == .nothing)
        #expect(HoldGesture.feedback(after: HoldGesture.announceAfter) == .pillAndClick)
        #expect(HoldGesture.feedback(after: 0.3) == .pillAndClick)
        #expect(HoldGesture.announceAfter < HoldGesture.chordWindow)
        // A chord after the feedback, inside the chord window, still cancels.
        var g = HoldGesture()
        _ = g.keyDown(at: 0)
        #expect(g.otherKey(at: HoldGesture.chordWindow - 0.01) == .cancel)
    }
}
