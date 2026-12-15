import AppKit
import ApplicationServices
import DictationCore
import os

/// Reads the text right before the cursor in the focused field through Accessibility, with a
/// hard time limit. The read starts at key up, on a background queue, so it runs while the speech
/// is transcribed and normally costs the paste nothing.
final class ContextProbe: @unchecked Sendable {
    /// Upper bound for one Accessibility call, and for how long the paste may wait on the read.
    static let limit: TimeInterval = 0.05
    /// Only the end of the text matters.
    static let tailLength = 64

    /// Terminals expose their whole scrollback, and the Accessibility caret is not the prompt
    /// cursor there, so they always use the fallback.
    static let terminals: Set<String> = ["com.apple.Terminal", "com.googlecode.iterm2", "dev.warp.Warp-Stable",
                                         "com.mitchellh.ghostty", "net.kovidgoyal.kitty", "org.alacritty", "io.alacritty"]

    static let textRoles: Set<String> = ["AXTextField", "AXTextArea", "AXComboBox", "AXSearchField"]

    /// Roles of a focused element that certainly takes no pasted text: file lists, tables, images,
    /// buttons. Deliberately short. Web pages and Electron apps report groups, web areas or
    /// nothing at all while a text field has the cursor, so anything not on this list counts as
    /// "may take text" and never triggers the "no text field" message.
    static let nonTextRoles: Set<String> = ["AXList", "AXOutline", "AXTable", "AXBrowser", "AXGrid", "AXImage",
                                            "AXButton", "AXCheckBox", "AXRadioButton", "AXSlider", "AXToolbar"]

    let app: String
    private let result = OSAllocatedUnfairLock<Read?>(initialState: nil)
    private let done = DispatchSemaphore(value: 0)
    private let started = Date()

    /// Everything one read finds out about the focused element.
    private struct Read: Sendable {
        var context: Joiner.Context = .unknown
        var following: Joiner.Following = .unknown
        var noTextField = false
        /// Whether the focused element is a password field, for the secure input decision.
        var focus: SecureInput.Focus = .unreadable
        /// The focused element's role, for the timing log only.
        var role: String?
    }

    init() {
        app = NSWorkspace.shared.frontmostApplication?.bundleIdentifier ?? "unknown"
        let skip = Self.terminals.contains(app)
        DispatchQueue.global(qos: .userInteractive).async { [result, done] in
            let read = skip ? Read() : Self.read()
            result.withLock { $0 = read }
            done.signal()
        }
    }

    /// Whether the front app is a terminal, where a dictation is usually a command.
    var isTerminal: Bool { Self.terminals.contains(app) }

    /// The context, waiting at most until `limit` after the read began. Late means unknown.
    func context() -> Joiner.Context {
        finished()?.context ?? .unknown
    }

    /// The character after the cursor, read in the same pass as the context.
    func following() -> Joiner.Following {
        finished()?.following ?? .unknown
    }

    /// Whether the focused field is a password field. Its text is never read. Unreadable when
    /// the read was late, failed, or skipped (terminals).
    var focus: SecureInput.Focus {
        finished()?.focus ?? .unreadable
    }

    /// The focused element's role, nil when unreadable.
    var focusedRole: String? {
        finished()?.role
    }

    /// True only when the focused element is known not to take text (see `nonTextRoles`). The
    /// paste is still sent; this only decides whether the user is told where the words went.
    var hasNoTextField: Bool {
        finished()?.noTextField ?? false
    }

    private func finished() -> Read? {
        let left = Self.limit - Date().timeIntervalSince(started)
        // Signal again after a successful wait, so a second caller does not wait out the limit.
        if done.wait(timeout: .now() + max(left, 0)) == .success { done.signal() }
        return result.withLock { $0 }
    }

    private static func read() -> Read {
        let system = AXUIElementCreateSystemWide()
        AXUIElementSetMessagingTimeout(system, Float(limit))
        guard let element: AXUIElement = copy(system, kAXFocusedUIElementAttribute) else { return Read() }
        AXUIElementSetMessagingTimeout(element, Float(limit))
        let subrole: String? = copy(element, kAXSubroleAttribute)
        let role: String? = copy(element, kAXRoleAttribute)
        if subrole == kAXSecureTextFieldSubrole { return Read(focus: .secure, role: role) }
        // An element that answers neither question tells nothing about passwords.
        guard role != nil || subrole != nil else { return Read() }
        if let role, nonTextRoles.contains(role) { return Read(noTextField: true, focus: .notSecure, role: role) }
        var read = surroundings(of: element)
        read.focus = .notSecure
        read.role = role
        return read
    }

    /// The text before the cursor and the character after it.
    private static func surroundings(of element: AXUIElement) -> Read {
        // Only real text fields. A web area or window can report an empty selection at 0, which
        // would wrongly read as "start of an empty field".
        guard let role: String = copy(element, kAXRoleAttribute), textRoles.contains(role) else { return Read() }
        guard let rangeValue: AXValue = copy(element, kAXSelectedTextRangeAttribute) else { return Read() }
        var selection = CFRange()
        guard AXValueGetValue(rangeValue, .cfRange, &selection), selection.location >= 0, selection.length >= 0 else { return Read() }
        let end = selection.location + selection.length

        var read = Read()
        // The few characters before the cursor or the selection start.
        if selection.location == 0 {
            read.context = .known(before: "")
        } else {
            let start = max(0, selection.location - tailLength)
            if let text = string(element, CFRange(location: start, length: selection.location - start)) {
                read.context = .known(before: text)
            }
        }
        // The one character after the cursor or the selection end.
        if let next = string(element, CFRange(location: end, length: 1)) {
            read.following = next.first.map { .character($0) } ?? .end
        } else if let count: Int = copy(element, kAXNumberOfCharactersAttribute), end >= count {
            read.following = .end
        }
        if read.context != .unknown, read.following != .unknown { return read }

        // Some fields only offer their whole value; take it only when it is small.
        if let count: Int = copy(element, kAXNumberOfCharactersAttribute), count > 100_000 { return read }
        guard let value: String = copy(element, kAXValueAttribute) else { return read }
        let utf16 = value.utf16
        guard end <= utf16.count else { return read }
        if read.context == .unknown {
            let cursor = utf16.index(utf16.startIndex, offsetBy: selection.location)
            let from = utf16.index(cursor, offsetBy: -min(tailLength, selection.location))
            read.context = .known(before: String(utf16[from..<cursor]) ?? "")
        }
        if read.following == .unknown {
            let after = utf16.index(utf16.startIndex, offsetBy: end)
            read.following = String(utf16[after...].prefix(2))?.first.map { .character($0) } ?? .end
        }
        return read
    }

    /// The text of a range of the element, through the parameterized attribute most fields offer.
    private static func string(_ element: AXUIElement, _ range: CFRange) -> String? {
        var range = range
        guard let parameter = AXValueCreate(.cfRange, &range) else { return nil }
        var value: CFTypeRef?
        guard AXUIElementCopyParameterizedAttributeValue(element, kAXStringForRangeParameterizedAttribute as CFString,
                                                         parameter, &value) == .success else { return nil }
        return value as? String
    }

    private static func copy<T>(_ element: AXUIElement, _ attribute: String) -> T? {
        var value: CFTypeRef?
        guard AXUIElementCopyAttributeValue(element, attribute as CFString, &value) == .success else { return nil }
        return value as? T
    }
}

/// Remembers our last paste and notices, from outside the target app, anything that may have
/// moved its cursor since: a click, typing, or switching apps.
@MainActor
final class PasteMemory {
    private(set) var last: Joiner.LastPaste?
    private(set) var activity: Joiner.Activity = .none
    private var monitors: [Any] = []
    private var isWatching = false

    /// Global monitors are passive (they never delay events) and need Accessibility, so they are
    /// installed once trust exists. Called repeatedly; only the first call installs anything.
    func startWatching() {
        guard !isWatching else { return }
        isWatching = true
        if let keys = NSEvent.addGlobalMonitorForEvents(matching: .keyDown, handler: { [weak self] event in
            MainActor.assumeIsolated { self?.keyDown(event) }
        }) { monitors.append(keys) }
        if let clicks = NSEvent.addGlobalMonitorForEvents(matching: [.leftMouseDown, .rightMouseDown], handler: { [weak self] _ in
            MainActor.assumeIsolated { self?.activity = .other }
        }) { monitors.append(clicks) }
        // NSWorkspace posts on its own notification center, never on the default one.
        NSWorkspace.shared.notificationCenter.addObserver(forName: NSWorkspace.didActivateApplicationNotification, object: nil,
                                                          queue: .main) { [weak self] _ in
            MainActor.assumeIsolated { self?.activity = .other }
        }
    }

    func remember(app: String, text: String) {
        last = Joiner.LastPaste(app: app, time: ProcessInfo.processInfo.systemUptime, text: text)
        activity = .none
    }

    private func keyDown(_ event: NSEvent) {
        guard last != nil else { return }
        // Our own Command V shows up here too.
        if event.modifierFlags.contains(.command), event.keyCode == Hotkey.pasteKeyCode { return }
        let isReturn = event.keyCode == 36 || event.keyCode == 76
        activity = isReturn ? .typedReturn : .other
    }
}
