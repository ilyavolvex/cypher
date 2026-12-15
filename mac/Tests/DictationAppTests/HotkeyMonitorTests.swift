// Test list, written before the code:
// - Fn pressed and released alone reports down, then up
// - the app's own Command V (marked) during an Fn hold is ignored and not swallowed; the hold
//   then ends normally with up
// - an unmarked key during an Fn hold reports otherKey and leaves the hold alone: the app decides
//   whether it was a chord; if the app keeps recording, the release still reports up
// - once the app has dropped the recording (endHold), the release reports nothing
// - Accessibility switched off: a tap the system disabled is not switched back on, the monitor
//   stops, and a hold in progress ends with up
// - while still trusted, a disabled tap does not stop the monitor's hold
// - stop() without a hold reports nothing
// - shortcuts macOS owns (Command C, V, Q, Tab, Space and the like) are refused
// - with a normal-key shortcut (Control Space) the marked Command V is ignored too
// - the tap switched off during a hold, key no longer down: the hold ends with up
// - the tap switched off during a hold, key still down: nothing; once the key reads up, the
//   twice-a-second check ends the hold with up
// - without a tap switch-off the check never ends a hold, whatever the key reads
// - after endHold (the recording cap) the key's real release reports nothing
// - a normal-key shortcut still held after endHold (the cap): its auto-repeat key downs are
//   swallowed and start nothing; the next fresh press starts a hold again
// - locked take (double-tap): Escape with the shortcut up is reported and swallowed; without a
//   locked take it passes through untouched
// - locked take: Escape with Command, Option, Control or Shift is neither reported nor swallowed
// - a key pressed right after a release of the shortcut is reported once as keyBetween and passes
//   through; with no release before it, or while locked, nothing is reported
// - locked take: the stop tap of fn, Right Option and Control Space reports down and up; a chord
//   during it reports otherKey and the other key is not swallowed; a key pressed with the
//   shortcut up is not reported and passes through
// - shortcut rules: only function keys may stand alone; Space, Return, Tab, Delete, arrows,
//   letters and digits need a modifier other than Shift; Escape is never allowed

import AppKit
import Carbon.HIToolbox
import DictationCore
import Testing
@testable import DictationApp

@MainActor
struct HotkeyMonitorTests {
    final class Recorder {
        var events: [HotkeyMonitor.Event] = []
    }

    private func monitor(_ hotkey: Hotkey = .fn, keyDown: Bool = true) -> (HotkeyMonitor, Recorder) {
        let monitor = HotkeyMonitor(hotkey: hotkey)
        let recorder = Recorder()
        monitor.onEvent = { recorder.events.append($0) }
        monitor.isKeyDown = { _ in keyDown }
        return (monitor, recorder)
    }

    private func key(_ code: Int, down: Bool = true, flags: CGEventFlags = [], marked: Bool = false) -> CGEvent {
        let event = CGEvent(keyboardEventSource: nil, virtualKey: CGKeyCode(code), keyDown: down)!
        event.flags = flags
        if marked { event.setIntegerValueField(.eventSourceUserData, value: Paster.syntheticEventMarker) }
        return event
    }

    private func fn(_ down: Bool, _ m: HotkeyMonitor) -> Bool {
        m.handle(type: .flagsChanged, event: key(kVK_Function, flags: down ? .maskSecondaryFn : []))
    }

    @Test func fnHoldReportsDownAndUp() {
        let (m, r) = monitor()
        _ = fn(true, m)
        _ = fn(false, m)
        #expect(r.events == [.down, .up])
    }

    @Test func ownPasteDuringFnHoldIsIgnored() {
        let (m, r) = monitor()
        _ = fn(true, m)
        let swallowedDown = m.handle(type: .keyDown, event: key(kVK_ANSI_V, flags: [.maskCommand, .maskSecondaryFn], marked: true))
        let swallowedUp = m.handle(type: .keyUp, event: key(kVK_ANSI_V, down: false, flags: .maskCommand, marked: true))
        _ = fn(false, m)
        #expect(!swallowedDown && !swallowedUp)
        #expect(r.events == [.down, .up])
    }

    @Test func userKeyDuringFnHoldIsReportedAndTheHoldGoesOn() {
        let (m, r) = monitor()
        _ = fn(true, m)
        let swallowed = m.handle(type: .keyDown, event: key(kVK_LeftArrow))
        #expect(!swallowed)
        _ = m.handle(type: .flagsChanged, event: key(kVK_Shift, flags: [.maskSecondaryFn, CGEventFlags(rawValue: 0x02)]))
        _ = fn(false, m)
        #expect(r.events == [.down, .otherKey, .otherKey, .up])
    }

    @Test func chordDroppedByTheAppEndsQuietly() {
        let (m, r) = monitor()
        _ = fn(true, m)
        _ = m.handle(type: .keyDown, event: key(kVK_LeftArrow))
        m.endHold()
        _ = m.handle(type: .keyDown, event: key(kVK_LeftArrow))
        _ = fn(false, m)
        #expect(r.events == [.down, .otherKey])
    }

    @Test func lostTrustStopsTheMonitorAndEndsTheHold() {
        let (m, r) = monitor()
        _ = fn(true, m)
        m.isTrusted = { false }
        let swallowed = m.handle(type: .tapDisabledByUserInput, event: key(0))
        #expect(!swallowed)
        #expect(!m.isRunning && !m.isWorking)
        #expect(r.events == [.down, .up])
        // Nothing is left of the hold: a late key up is not reported twice.
        _ = fn(false, m)
        #expect(r.events == [.down, .up])
    }

    @Test func disabledTapWhileTrustedKeepsTheHold() {
        let (m, r) = monitor(keyDown: true)
        m.isTrusted = { true }
        _ = fn(true, m)
        _ = m.handle(type: .tapDisabledByTimeout, event: key(0))
        #expect(r.events == [.down])
        _ = fn(false, m)
        #expect(r.events == [.down, .up])
    }

    @Test func stopWithoutAHoldReportsNothing() {
        let (m, r) = monitor()
        m.stop()
        #expect(r.events.isEmpty)
        #expect(!m.isRunning)
    }

    @Test func ownPasteDuringNormalKeyHoldIsIgnored() {
        let shortcut = Hotkey(keyCode: UInt16(kVK_Space), modifiers: NSEvent.ModifierFlags.control.rawValue)
        let (m, r) = monitor(shortcut)
        #expect(m.handle(type: .keyDown, event: key(kVK_Space, flags: .maskControl)))
        _ = m.handle(type: .keyDown, event: key(kVK_ANSI_V, flags: .maskCommand, marked: true))
        #expect(m.handle(type: .keyUp, event: key(kVK_Space, down: false, flags: .maskControl)))
        #expect(r.events == [.down, .up])
    }

    @Test func tapOffAndKeyReleasedEndsHold() {
        let (m, r) = monitor(keyDown: false)
        m.isTrusted = { true }
        _ = fn(true, m)
        _ = m.handle(type: .tapDisabledByTimeout, event: key(0))
        #expect(r.events == [.down, .up])
        // The key up that arrives late, if at all, does nothing more.
        _ = fn(false, m)
        #expect(r.events == [.down, .up])
    }

    @Test func tapOffWithKeyStillDownWaitsForTheCheck() {
        let (m, r) = monitor(keyDown: true)
        m.isTrusted = { true }
        _ = fn(true, m)
        _ = m.handle(type: .tapDisabledByUserInput, event: key(0))
        m.checkHeldKey()
        #expect(r.events == [.down])
        m.isKeyDown = { _ in false }
        m.checkHeldKey()
        #expect(r.events == [.down, .up])
    }

    @Test func checkNeverEndsANormalHold() {
        let (m, r) = monitor(keyDown: false)
        _ = fn(true, m)
        m.checkHeldKey()
        #expect(r.events == [.down])
    }

    @Test func releaseAfterEndHoldReportsNothing() {
        let (m, r) = monitor()
        _ = fn(true, m)
        m.endHold()
        _ = fn(false, m)
        #expect(r.events == [.down])
    }

    @Test func autoRepeatAfterTheCapStartsNothing() {
        let shortcut = Hotkey(keyCode: UInt16(kVK_Space), modifiers: NSEvent.ModifierFlags.control.rawValue)
        let (m, r) = monitor(shortcut)
        #expect(m.handle(type: .keyDown, event: key(kVK_Space, flags: .maskControl)))
        m.endHold()
        let repeated = key(kVK_Space, flags: .maskControl)
        repeated.setIntegerValueField(.keyboardEventAutorepeat, value: 1)
        #expect(m.handle(type: .keyDown, event: repeated))
        #expect(!m.isHolding)
        _ = m.handle(type: .keyUp, event: key(kVK_Space, down: false, flags: .maskControl))
        #expect(r.events == [.down])
        #expect(m.handle(type: .keyDown, event: key(kVK_Space, flags: .maskControl)))
        #expect(r.events == [.down, .down])
    }

    @Test func escapeWhileLockedIsTakenForTheTake() {
        let (m, r) = monitor()
        #expect(!m.handle(type: .keyDown, event: key(kVK_Escape)))
        #expect(r.events.isEmpty)
        m.isLocked = true
        #expect(m.handle(type: .keyDown, event: key(kVK_Escape)))
        #expect(r.events == [.escape])
    }

    @Test func escapeWithModifiersWhileLockedPassesThrough() {
        let (m, r) = monitor()
        m.isLocked = true
        #expect(!m.handle(type: .keyDown, event: key(kVK_Escape, flags: [.maskCommand, .maskAlternate])))
        #expect(!m.handle(type: .keyDown, event: key(kVK_Escape, flags: .maskShift)))
        #expect(r.events.isEmpty)
    }

    @Test func keyRightAfterAReleaseIsReportedOnce() {
        let space = Hotkey(keyCode: UInt16(kVK_Space), modifiers: NSEvent.ModifierFlags.control.rawValue)
        for hotkey in [Hotkey.fn, space] {
            let (m, r) = monitor(hotkey)
            #expect(!m.handle(type: .keyDown, event: key(kVK_ANSI_A)))
            if hotkey == .fn {
                _ = fn(true, m)
                _ = fn(false, m)
            } else {
                _ = m.handle(type: .keyDown, event: key(kVK_Space, flags: .maskControl))
                _ = m.handle(type: .keyUp, event: key(kVK_Space, down: false, flags: .maskControl))
            }
            #expect(!m.handle(type: .keyDown, event: key(kVK_ANSI_A)))
            #expect(!m.handle(type: .keyDown, event: key(kVK_ANSI_B)))
            #expect(r.events == [.down, .up, .keyBetween], "\(hotkey.name): \(r.events)")
        }
    }

    @Test func lockedStopTapAndChordReachTheApp() {
        let space = Hotkey(keyCode: UInt16(kVK_Space), modifiers: NSEvent.ModifierFlags.control.rawValue)
        for hotkey in [Hotkey.fn, Hotkey.rightOption, space] {
            let (m, r) = monitor(hotkey)
            m.isLocked = true
            func press(_ down: Bool) {
                switch hotkey {
                case .fn: _ = fn(down, m)
                case .rightOption:
                    _ = m.handle(type: .flagsChanged, event: key(kVK_RightOption, flags: down ? CGEventFlags(rawValue: 0x80040) : []))
                default:
                    _ = m.handle(type: down ? .keyDown : .keyUp, event: key(kVK_Space, down: down, flags: .maskControl))
                }
            }
            // A key with the shortcut up: not reported, not swallowed.
            #expect(!m.handle(type: .keyDown, event: key(kVK_ANSI_A)))
            press(true)
            press(false)
            press(true)
            #expect(!m.handle(type: .keyDown, event: key(kVK_ANSI_C)), "\(hotkey.name)")
            press(false)
            #expect(r.events == [.down, .up, .down, .otherKey, .up], "\(hotkey.name): \(r.events)")
        }
    }

    /// The monitor and the gesture together, the way AppModel wires them, with the gesture's
    /// clock driven by the test. Returns the gesture's actions.
    private func wired(_ hotkey: Hotkey, _ steps: [(HotkeyMonitor) -> Void], times: [Double]) -> [TakeGesture.Action] {
        let m = HotkeyMonitor(hotkey: hotkey)
        m.isKeyDown = { _ in true }
        var g = TakeGesture()
        var actions: [TakeGesture.Action] = []
        var clock = times.makeIterator()
        m.onEvent = { event in
            let now = clock.next() ?? 99
            switch event {
            case .down: actions.append(g.keyDown(at: now))
            case .up: actions.append(g.keyUp(at: now))
            case .escape: actions.append(g.escape())
            case .otherKey: actions.append(g.otherKey(at: now))
            case .keyBetween: g.keyBetween()
            }
        }
        for step in steps { step(m) }
        return actions
    }

    @Test func fnDoubleTapLocksThroughTheMonitor() {
        // Down, up, down, up of fn: taps of 120 ms with 250 ms between them.
        let actions = wired(.fn, [{ _ = self.fn(true, $0) }, { _ = self.fn(false, $0) },
                                  { _ = self.fn(true, $0) }, { _ = self.fn(false, $0) }],
                            times: [0, 0.12, 0.37, 0.49])
        #expect(actions.last == .lock, "\(actions)")
    }

    @Test func globeKeyEventOfFnDoesNotSpoilTheDoubleTap() {
        // A Globe keyboard can send fn's own key event (0xB3) next to the flag change, here on
        // both presses and releases. It is the shortcut itself, not another key.
        let globe = Int(HotkeyMonitor.globeKeyCode)
        let press: (HotkeyMonitor) -> Void = { m in
            _ = self.fn(true, m)
            _ = m.handle(type: .keyDown, event: self.key(globe, flags: .maskSecondaryFn))
        }
        let release: (HotkeyMonitor) -> Void = { m in
            _ = self.fn(false, m)
            _ = m.handle(type: .keyDown, event: self.key(globe))
            _ = m.handle(type: .keyUp, event: self.key(globe, down: false))
        }
        let actions = wired(.fn, [press, release, press, release], times: [0, 0.12, 0.37, 0.49])
        #expect(actions.last == .lock, "\(actions)")
    }

    @Test func realKeyBetweenTapsStillPreventsTheLock() {
        let actions = wired(.fn, [{ _ = self.fn(true, $0) }, { _ = self.fn(false, $0) },
                                  { _ = $0.handle(type: .keyDown, event: self.key(kVK_ANSI_A)) },
                                  { _ = self.fn(true, $0) }, { _ = self.fn(false, $0) }],
                            times: [0, 0.12, 0.37, 0.49])
        #expect(actions.last != .lock, "\(actions)")
    }

    @Test func shortcutRules() {
        let none: NSEvent.ModifierFlags = []
        #expect(Hotkey.isAllowed(keyCode: UInt16(kVK_F5), modifiers: none))
        #expect(Hotkey.isAllowed(keyCode: UInt16(kVK_F19), modifiers: none))
        for bare in [kVK_Space, kVK_Return, kVK_Tab, kVK_Delete, kVK_LeftArrow, kVK_Home, kVK_ANSI_A, kVK_ANSI_1] {
            #expect(!Hotkey.isAllowed(keyCode: UInt16(bare), modifiers: none), "key \(bare)")
        }
        #expect(!Hotkey.isAllowed(keyCode: UInt16(kVK_ANSI_A), modifiers: .shift))
        #expect(!Hotkey.isAllowed(keyCode: UInt16(kVK_Escape), modifiers: none))
        #expect(!Hotkey.isAllowed(keyCode: UInt16(kVK_Escape), modifiers: .command))
        #expect(Hotkey.isAllowed(keyCode: UInt16(kVK_Space), modifiers: .control))
        #expect(Hotkey.isAllowed(keyCode: UInt16(kVK_ANSI_D), modifiers: [.command, .shift]))
        // The monitor swallows the shortcut everywhere, so these would take Copy, Paste, Quit,
        // the app switcher or Spotlight away from the whole system.
        for owned in [kVK_ANSI_C, kVK_ANSI_V, kVK_ANSI_X, kVK_ANSI_Z, kVK_ANSI_A, kVK_ANSI_Q, kVK_ANSI_W, kVK_Tab, kVK_Space, kVK_ANSI_Comma] {
            #expect(!Hotkey.isAllowed(keyCode: UInt16(owned), modifiers: .command), "command key \(owned)")
        }
        #expect(Hotkey.isAllowed(keyCode: UInt16(kVK_ANSI_C), modifiers: [.command, .option]))
        #expect(Hotkey.isAllowed(keyCode: UInt16(kVK_ANSI_C), modifiers: .control))
    }
}
