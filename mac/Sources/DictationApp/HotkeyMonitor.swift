import AppKit
import Carbon.HIToolbox
import DictationCore

/// Watches the keyboard system-wide through a Core Graphics event tap and reports hold-to-talk
/// presses. An event tap (rather than an NSEvent monitor) is needed so Escape can be swallowed
/// while dictating and a normal-key shortcut does not type into the front app.
/// Requires Accessibility permission; `start()` returns false until it is granted.
///
/// The tap is active (it can hold events back), so it must never outlive the permission: a tap
/// left in place after Accessibility is switched off can stall the keyboard for the whole
/// session. `stop()` removes it, and a tap the system switched off is only switched back on
/// while the app is still trusted.
@MainActor
final class HotkeyMonitor {
    /// `keyBetween`: another key went down shortly after the shortcut was released, so that
    /// release cannot be the first tap of a double-tap. Reported only in that short gap.
    enum Event { case down, up, escape, otherKey, keyBetween }

    var hotkey: Hotkey
    /// Paused while the shortcut recorder in Settings is listening.
    var isPaused = false
    /// A take is recording hands free (double-tap). Escape is then taken for it although the
    /// shortcut is not held; every other key passes through as usual.
    var isLocked = false
    var onEvent: ((Event) -> Void)?

    private var tap: CFMachPort?
    private var source: CFRunLoopSource?
    /// Whether Accessibility is still granted; replaced in tests.
    var isTrusted: () -> Bool = { AXIsProcessTrusted() }
    private var held = false { didSet { keyUpMayBeLost = false } }
    /// When the user last released the shortcut, while a second press of a double-tap may still come.
    private var releasedAt: TimeInterval?
    /// What the last otherKey or keyBetween report was about, for the timing log.
    private(set) var lastReportedKey = ""

    /// Key code of the Globe key on Apple keyboards. Besides its fn flag change it can arrive as
    /// a key event of its own; that is the shortcut itself, never another key.
    static let globeKeyCode: UInt16 = 0xB3
    /// Set when the tap was switched off during a hold, so the key up may never arrive.
    private var keyUpMayBeLost = false
    /// Reads whether the shortcut key is physically down; replaced in tests.
    var isKeyDown: (Hotkey) -> Bool = HotkeyMonitor.isPhysicallyDown

    init(hotkey: Hotkey) {
        self.hotkey = hotkey
    }

    var isRunning: Bool { tap != nil }

    /// The shortcut key is down right now, as far as the events say.
    var isHolding: Bool { held }

    /// Installed and actually enabled by the system.
    var isWorking: Bool {
        guard let tap else { return false }
        return CGEvent.tapIsEnabled(tap: tap)
    }

    @discardableResult
    func start() -> Bool {
        if tap != nil { return true }
        let mask = (1 << CGEventType.flagsChanged.rawValue) | (1 << CGEventType.keyDown.rawValue) | (1 << CGEventType.keyUp.rawValue)
        guard let tap = CGEvent.tapCreate(
            tap: .cgSessionEventTap, place: .headInsertEventTap, options: .defaultTap,
            eventsOfInterest: CGEventMask(mask),
            callback: { _, type, event, refcon in
                let monitor = Unmanaged<HotkeyMonitor>.fromOpaque(refcon!).takeUnretainedValue()
                // The tap's run loop source is on the main run loop, so this runs on the main thread.
                let swallow = MainActor.assumeIsolated { monitor.handle(type: type, event: event) }
                return swallow ? nil : Unmanaged.passUnretained(event)
            },
            userInfo: Unmanaged.passUnretained(self).toOpaque()
        ) else { return false }
        self.tap = tap
        let source = CFMachPortCreateRunLoopSource(nil, tap, 0)
        self.source = source
        CFRunLoopAddSource(CFRunLoopGetMain(), source, .commonModes)
        CGEvent.tapEnable(tap: tap, enable: true)
        return true
    }

    /// Switches on a tap that exists but that the system reports as off, while the app is still
    /// trusted. Used while launch settles: right after login the tap may not be up yet.
    func reviveIfDisabled() {
        guard let tap, !CGEvent.tapIsEnabled(tap: tap), isTrusted() else { return }
        CGEvent.tapEnable(tap: tap, enable: true)
    }

    /// Takes the tap out of the event stream for good: switched off, off the run loop, port
    /// closed. Called when Accessibility goes away; `start()` builds a new tap when it returns.
    /// A hold in progress ends as if the key was released, so what was said is still transcribed.
    func stop() {
        if let tap {
            CGEvent.tapEnable(tap: tap, enable: false)
            if let source { CFRunLoopRemoveSource(CFRunLoopGetMain(), source, .commonModes) }
            CFMachPortInvalidate(tap)
        }
        tap = nil
        source = nil
        if held {
            held = false
            onEvent?(.up)
        }
    }

    /// Returns true when the event should be swallowed.
    func handle(type: CGEventType, event: CGEvent) -> Bool {
        // macOS turns a tap off if a callback is slow or on some secure input changes; turn it back on.
        if type == .tapDisabledByTimeout || type == .tapDisabledByUserInput {
            // Unless the permission is gone: switching an untrusted tap back on is how a keyboard
            // gets stuck. Then the tap is removed instead.
            guard isTrusted() else { stop(); return false }
            if let tap { CGEvent.tapEnable(tap: tap, enable: true) }
            // Events were lost while the tap was off, maybe the key up of this hold. From now on
            // `checkHeldKey` compares the hold with the key's real state.
            if held { keyUpMayBeLost = true }
            checkHeldKey()
            return false
        }
        // The app's own Command V (an earlier dictation being pasted) is not the user pressing
        // another key, and must not cancel a dictation that started meanwhile.
        if event.getIntegerValueField(.eventSourceUserData) == Paster.syntheticEventMarker { return false }
        guard !isPaused else { return false }
        let keyCode = UInt16(event.getIntegerValueField(.keyboardEventKeycode))

        if type == .flagsChanged {
            if let key = Hotkey.modifierKeys[keyCode], hotkey.isModifierOnly {
                if keyCode == hotkey.keyCode {
                    let down = event.flags.rawValue & key.mask != 0
                    if down, !held, !otherModifiersDown(event.flags, except: key.mask) {
                        held = true
                        onEvent?(.down)
                    } else if !down, held {
                        held = false
                        releasedAt = ProcessInfo.processInfo.systemUptime
                        onEvent?(.up)
                    }
                } else if !held, event.flags.rawValue & key.mask != 0 {
                    noteKeyBetween("modifier \(keyCode)")
                } else if held, event.flags.rawValue & key.mask != 0 {
                    lastReportedKey = "modifier \(keyCode)"
                    // Another modifier joined. Whether that makes it a keyboard shortcut or a key
                    // brushed during a long dictation depends on how long the hold has lasted,
                    // which the app decides; it calls `endHold()` when the recording is dropped.
                    onEvent?(.otherKey)
                }
            }
            return false
        }

        let isDown = type == .keyDown
        // While locked only a bare Escape is taken: Command Option Escape and the like still reach
        // the system and leave the take running.
        let bare = NSEvent.ModifierFlags(rawValue: UInt(event.flags.rawValue)).intersection(Hotkey.relevantModifiers).isEmpty
        if isDown, keyCode == UInt16(kVK_Escape), held || (isLocked && bare) {
            held = false
            onEvent?(.escape)
            return true
        }
        if hotkey.isModifierOnly {
            // The shortcut's own key event (fn on a Globe keyboard) is not another key.
            let own = keyCode == hotkey.keyCode || (hotkey == .fn && keyCode == Self.globeKeyCode)
            if isDown, !own { reportOther(keyCode) }
            return false
        }

        // A normal key shortcut.
        guard keyCode == hotkey.keyCode else {
            if isDown { reportOther(keyCode) }
            return false
        }
        if isDown {
            if !held {
                let flags = NSEvent.ModifierFlags(rawValue: UInt(event.flags.rawValue)).intersection(Hotkey.relevantModifiers)
                guard flags == hotkey.modifierFlags else { noteKeyBetween("key \(keyCode) with other modifiers"); return false }
                // Auto-repeat of a key that is still down from an earlier hold, one the app ended
                // on its own (the length cap) or that began before a restart of the monitor. Only
                // a fresh press starts a dictation; otherwise the cap would start a new take at once.
                guard event.getIntegerValueField(.keyboardEventAutorepeat) == 0 else { return true }
                held = true
                onEvent?(.down)
            }
            return true // also swallows auto-repeat
        }
        if held {
            held = false
            releasedAt = ProcessInfo.processInfo.systemUptime
            onEvent?(.up)
            return true
        }
        return false
    }

    /// Another key went down: a chord while the shortcut is held, else maybe a key between taps.
    private func reportOther(_ keyCode: UInt16) {
        if held {
            lastReportedKey = "key \(keyCode)"
            onEvent?(.otherKey)
        } else {
            noteKeyBetween("key \(keyCode)")
        }
    }

    /// Reports a key pressed in the gap after a release in which a second tap could still lock a
    /// take. Only reported, never held back or swallowed, and at most once per release.
    private func noteKeyBetween(_ what: String) {
        guard !isLocked, let released = releasedAt else { return }
        releasedAt = nil
        lastReportedKey = what
        if ProcessInfo.processInfo.systemUptime - released <= TakeGesture.gapMax { onEvent?(.keyBetween) }
    }

    /// Called twice a second by the app. Only after the tap was off during a hold does the key's
    /// real state decide: a hold whose key is no longer down ends as if released. Normal holds
    /// rely on the key events alone.
    func checkHeldKey() {
        guard held, keyUpMayBeLost, !isKeyDown(hotkey) else { return }
        held = false
        onEvent?(.up)
    }

    /// Forgets the current hold without reporting it, when the app ends a recording on its own
    /// (the length cap, or a chord). The key's real release then does nothing.
    func endHold() {
        held = false
    }

    nonisolated static func isPhysicallyDown(_ hotkey: Hotkey) -> Bool {
        // Either source saying "down" counts: wrongly ending a hold loses speech, while a hold
        // that lasts too long is still stopped by the recording cap.
        if let key = Hotkey.modifierKeys[hotkey.keyCode],
           CGEventSource.flagsState(.combinedSessionState).rawValue & key.mask != 0 { return true }
        return CGEventSource.keyState(.combinedSessionState, key: CGKeyCode(hotkey.keyCode))
    }

    /// Whether any modifier other than the hotkey itself is down, such as Command while pressing
    /// Right Option: then the user is pressing a shortcut and we stay out of the way.
    private func otherModifiersDown(_ flags: CGEventFlags, except mask: UInt64) -> Bool {
        Hotkey.modifierKeys.values.contains { $0.mask != mask && flags.rawValue & $0.mask != 0 }
    }
}
