// Test list, written before the code:
// Hold, unchanged:
// - key down starts, key up finishes with the held duration; auto-repeat downs do nothing
// - a stray key up does nothing; Escape while held cancels and the key up after it does nothing
// - another key early in the hold cancels (chord), a later one is ignored and the hold finishes
// - a single tap (down, up) starts and finishes like a hold; nothing locks
// - the cap (end) during a hold finishes it like a key up
// Double-tap lock, boundaries from the brief:
// - first tap 249 ms locks, 251 ms does not (the second press is then a plain hold take)
// - gap 399 ms locks, 401 ms does not
// - second press 299 ms locks, 301 ms is a plain hold that finishes with its own duration
// - the take of a locked double-tap starts at the second key down (start returned there)
// - a chord during the first tap (other key between its down and up) means no lock
// - a chord during the second press cancels it like any hold (no lock, no take)
// - auto-repeat key downs during either press change nothing
// While locked:
// - a clean tap stops: finish with the duration from the second key down to this key up
// - a long press with no other key also stops at its key up
// - a chord (shortcut down, other key, shortcut up) does not stop; the next clean tap does
// - Escape cancels, also with the shortcut down; key up afterwards does nothing
// - auto-repeat while the stop press is down does nothing extra
// - the cap (end) finishes the locked take from the second key down
// - after a stop the stop tap does not count as the first tap of a new double-tap
// - after a lock, a third quick press is a stop, not a new lock
// - tap, another key, tap: no lock (the second press is a plain hold take)
// - modifier-only shortcuts and key combinations behave alike: the gesture sees only down, up,
//   other key and Escape, so one sequence per case covers both (the monitor tests cover how fn,
//   Right Option and Control Space reach these events)

import Testing
@testable import DictationCore

/// Durations are differences of times in seconds, so they are compared with a tolerance.
infix operator ~~: ComparisonPrecedence
private func ~~ (action: TakeGesture.Action, duration: Double) -> Bool {
    guard case .finish(let d) = action else { return false }
    return abs(d - duration) < 1e-9
}

struct TakeGestureTests {
    /// Runs a clean double-tap: first press `tap` long, `gap` until the second down, second press
    /// `second` long, starting at `t0`. Returns the actions of the four events.
    private func doubleTap(_ g: inout TakeGesture, t0: Double = 10, tap: Double = 0.1, gap: Double = 0.2,
                           second: Double = 0.1) -> [TakeGesture.Action] {
        let down2 = t0 + tap + gap
        return [g.keyDown(at: t0), g.keyUp(at: t0 + tap), g.keyDown(at: down2), g.keyUp(at: down2 + second)]
    }

    // MARK: Hold, unchanged

    @Test func holdStartsAndFinishes() {
        var g = TakeGesture()
        #expect(g.keyDown(at: 10) == .start)
        #expect(g.keyDown(at: 10.3) == .none) // auto-repeat
        #expect(g.keyUp(at: 12.5) ~~ (2.5))
        #expect(!g.isHeld && !g.isLocked)
    }

    @Test func strayKeyUp() {
        var g = TakeGesture()
        #expect(g.keyUp(at: 3) == .none)
    }

    @Test func escapeCancelsHold() {
        var g = TakeGesture()
        _ = g.keyDown(at: 0)
        #expect(g.escape() == .cancel)
        #expect(g.keyUp(at: 1) == .none)
        #expect(g.escape() == .none)
    }

    @Test func chordCancelsHoldAndTheNextPressStartsAgain() {
        var g = TakeGesture()
        _ = g.keyDown(at: 0)
        #expect(g.otherKey(at: 0.2) == .cancel)
        // The monitor forgets the hold, so no key up arrives; the next press is a fresh one.
        #expect(g.keyDown(at: 3) == .start)
        #expect(g.keyUp(at: 4) ~~ (1))
    }

    @Test func laterKeyIsIgnored() {
        var g = TakeGesture()
        _ = g.keyDown(at: 10)
        #expect(g.otherKey(at: 10 + HoldGesture.chordWindow) == .none)
        #expect(g.keyUp(at: 75) ~~ (65))
    }

    @Test func singleTapDoesNotLock() {
        var g = TakeGesture()
        #expect(g.keyDown(at: 0) == .start)
        #expect(g.keyUp(at: 0.1) ~~ (0.1))
        #expect(!g.isLocked)
        // Long after: a plain hold again.
        #expect(g.keyDown(at: 5) == .start)
        #expect(g.keyUp(at: 5.1) ~~ (0.1))
        #expect(!g.isLocked)
    }

    @Test func capFinishesHold() {
        var g = TakeGesture()
        _ = g.keyDown(at: 0)
        #expect(g.end(at: 600) ~~ (600))
        #expect(g.keyUp(at: 601) == .none)
        #expect(g.keyDown(at: 602) == .start)
    }

    // MARK: Double-tap boundaries

    @Test func cleanDoubleTapLocks() {
        var g = TakeGesture()
        let actions = doubleTap(&g)
        #expect(actions[0] == .start && actions[1] ~~ 0.1 && actions[2] == .start && actions[3] == .lock)
        #expect(g.isLocked && !g.isHeld)
    }

    @Test func firstTapLength() {
        var a = TakeGesture()
        #expect(doubleTap(&a, tap: 0.249).last == .lock)
        var b = TakeGesture()
        #expect(doubleTap(&b, tap: 0.251).last! ~~ (0.1))
        #expect(!b.isLocked)
    }

    @Test func gapLength() {
        var a = TakeGesture()
        #expect(doubleTap(&a, gap: 0.399).last == .lock)
        var b = TakeGesture()
        #expect(doubleTap(&b, gap: 0.401).last! ~~ (0.1))
        #expect(!b.isLocked)
    }

    @Test func secondPressLength() {
        var a = TakeGesture()
        #expect(doubleTap(&a, second: 0.299).last == .lock)
        var b = TakeGesture()
        // Held past 300 ms: an ordinary hold take that started at the second key down.
        let actions = doubleTap(&b, second: 0.301)
        #expect(actions[2] == .start)
        #expect(actions[3] ~~ (0.301))
        #expect(!b.isLocked)
    }

    @Test func chordDuringFirstTapPreventsLock() {
        var g = TakeGesture()
        _ = g.keyDown(at: 0)
        // Late enough in a hold not to cancel it, but the tap is no longer clean. Here inside the
        // chord window, so it also cancels the take, as today.
        #expect(g.otherKey(at: 0.05) == .cancel)
        #expect(g.keyDown(at: 0.2) == .start)
        #expect(g.keyUp(at: 0.3) ~~ (0.1))
        #expect(!g.isLocked)
    }

    @Test func chordDuringSecondPressCancelsIt() {
        var g = TakeGesture()
        _ = g.keyDown(at: 0)
        _ = g.keyUp(at: 0.1)
        _ = g.keyDown(at: 0.3)
        #expect(g.otherKey(at: 0.35) == .cancel)
        #expect(g.keyUp(at: 0.4) == .none)
        #expect(!g.isLocked)
    }

    @Test func autoRepeatDuringPressesChangesNothing() {
        var g = TakeGesture()
        #expect(g.keyDown(at: 0) == .start)
        #expect(g.keyDown(at: 0.05) == .none)
        #expect(g.keyUp(at: 0.1) ~~ (0.1))
        #expect(g.keyDown(at: 0.3) == .start)
        #expect(g.keyDown(at: 0.35) == .none)
        #expect(g.keyUp(at: 0.4) == .lock)
    }

    @Test func keyBetweenTheTapsPreventsLock() {
        var g = TakeGesture()
        _ = g.keyDown(at: 0)
        _ = g.keyUp(at: 0.1)
        g.keyBetween()
        #expect(g.keyDown(at: 0.3) == .start)
        #expect(g.keyUp(at: 0.4) ~~ 0.1)
        #expect(!g.isLocked)
    }

    // MARK: Locked

    @Test func cleanTapStopsLockedTake() {
        var g = TakeGesture()
        _ = doubleTap(&g) // second down at 10.3
        #expect(g.keyDown(at: 40) == .none)
        #expect(g.keyUp(at: 40.1) ~~ (40.1 - 10.3))
        #expect(!g.isLocked)
    }

    @Test func longPressAlsoStopsLockedTake() {
        var g = TakeGesture()
        _ = doubleTap(&g)
        _ = g.keyDown(at: 20)
        #expect(g.keyUp(at: 22) ~~ (22 - 10.3))
    }

    @Test func chordWhileLockedDoesNotStop() {
        var g = TakeGesture()
        _ = doubleTap(&g)
        _ = g.keyDown(at: 20)
        #expect(g.otherKey(at: 20.05) == .none)
        #expect(g.keyUp(at: 20.2) == .none)
        #expect(g.isLocked)
        // A key on its own (shortcut not down) changes nothing either.
        #expect(g.otherKey(at: 21) == .none)
        #expect(g.isLocked)
        _ = g.keyDown(at: 30)
        #expect(g.keyUp(at: 30.1) ~~ (30.1 - 10.3))
    }

    @Test func escapeCancelsLockedTake() {
        var g = TakeGesture()
        _ = doubleTap(&g)
        #expect(g.escape() == .cancel)
        #expect(!g.isLocked)
        #expect(g.keyUp(at: 30) == .none)
        #expect(g.escape() == .none)
    }

    @Test func escapeDuringStopPressCancels() {
        var g = TakeGesture()
        _ = doubleTap(&g)
        _ = g.keyDown(at: 20)
        #expect(g.escape() == .cancel)
        #expect(g.keyUp(at: 20.1) == .none)
        #expect(g.keyDown(at: 25) == .start)
    }

    @Test func autoRepeatDuringStopPress() {
        var g = TakeGesture()
        _ = doubleTap(&g)
        #expect(g.keyDown(at: 20) == .none)
        #expect(g.keyDown(at: 20.5) == .none)
        #expect(g.keyDown(at: 20.6) == .none)
        #expect(g.keyUp(at: 21) ~~ (21 - 10.3))
    }

    @Test func capFinishesLockedTake() {
        var g = TakeGesture()
        _ = doubleTap(&g)
        #expect(g.end(at: 610.3) ~~ (600))
        #expect(!g.isLocked)
        #expect(g.end(at: 611) == .none)
        #expect(g.keyDown(at: 612) == .start)
    }

    @Test func capDuringStopPress() {
        var g = TakeGesture()
        _ = doubleTap(&g)
        _ = g.keyDown(at: 610)
        #expect(g.end(at: 610.3) ~~ (600))
        // The monitor forgot the press; its real release does nothing.
        #expect(g.keyUp(at: 610.4) == .none)
    }

    @Test func stopTapIsNotTheFirstTapOfANewDoubleTap() {
        var g = TakeGesture()
        _ = doubleTap(&g)
        _ = g.keyDown(at: 20)
        _ = g.keyUp(at: 20.1)
        // Pressed again quickly and released quickly: a short hold, not a new lock.
        #expect(g.keyDown(at: 20.3) == .start)
        #expect(g.keyUp(at: 20.4) ~~ (0.1))
        #expect(!g.isLocked)
    }

    @Test func thirdQuickPressStops() {
        var g = TakeGesture()
        _ = doubleTap(&g) // locked at 10.4
        #expect(g.keyDown(at: 10.6) == .none)
        #expect(g.keyUp(at: 10.7) ~~ (0.4))
        #expect(!g.isLocked)
    }

    @Test func newDoubleTapAfterAStoppedLock() {
        var g = TakeGesture()
        _ = doubleTap(&g)
        _ = g.keyDown(at: 20)
        _ = g.keyUp(at: 20.1)
        let again = doubleTap(&g, t0: 30)
        #expect(again[0] == .start && again[1] ~~ 0.1 && again[2] == .start && again[3] == .lock)
    }
}
