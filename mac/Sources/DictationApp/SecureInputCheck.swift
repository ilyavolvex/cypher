import AppKit
import ApplicationServices
import Carbon.HIToolbox
import DictationCore
import IOKit
import os

/// Reads who holds macOS secure input and asks `SecureInput.decide` whether that makes the
/// current take a password context. Every place that decides on secure input (History, kept
/// debug audio, live text in the preview and the pill) asks here, so the rule exists once. The
/// paste does not ask: it is attempted whatever the decision (see Paster).
///
/// Callable from any thread: the live text preview ticks off the main actor.
enum SecureInputCheck {
    /// The holder as the window server reports it. Verified on macOS 26 (Darwin 27): the session
    /// dictionary carries it as a CFNumber under this key, the same key ioreg shows in
    /// IOConsoleUsers. It is not in the SDK headers.
    static let holderKey = "kCGSSessionSecureInputPID"

    /// One reading: the verdict plus the facts it came from, for the timing log.
    struct Reading {
        let verdict: SecureInput.Verdict
        let facts: SecureInput.Facts
        /// The focused element's role, nil when it could not be read.
        let focusedRole: String?

        /// What the paste is told about secure input: only a password context counts. A
        /// background app holding the flag (Terminal's Secure Keyboard Entry, a browser tab, a
        /// password manager), a stale flag or a focused plain field must not cost the user their
        /// clipboard, so the paste restores it as usual then.
        var keepsTranscriptOnClipboard: Bool { verdict.isPasswordContext }

        /// One timing log line for a take made with secure input on. The IORegistry copy of the
        /// holder is named only when it differs: on 2026-12-10 it still named a Chrome that had
        /// quit while the session dictionary named the front app, and the log should show which
        /// of the two a decision rested on.
        func logNote(pasteAttempted: Bool) -> String {
            var parts = ["secure input on", "holder " + SecureInputCheck.describe(facts.holderPID)]
            let registry = SecureInputCheck.registryHolderPID()
            if registry != facts.holderPID { parts.append("IORegistry holder " + SecureInputCheck.describe(registry)) }
            parts.append("front " + SecureInputCheck.describe(facts.frontmostPID))
            parts.append("focused " + (facts.focus == .unreadable ? "unreadable" : (focusedRole ?? "no role") + (facts.focus == .secure ? " (secure)" : "")))
            parts.append("decision: " + verdict.rawValue)
            if pasteAttempted { parts.append("paste attempted under secure input") }
            return parts.joined(separator: " | ")
        }
    }

    /// The decision now. `focus` and `role` are passed when the caller already read the focused
    /// element (the paste's ContextProbe); otherwise, with the flag on, they are read here. With
    /// the flag off only a passed password field can matter, so nothing is read.
    static func read(focus: SecureInput.Focus? = nil, role: String? = nil) -> Reading {
        let flagOn = IsSecureEventInputEnabled()
        var focus = focus
        var role = role
        if focus == nil, flagOn { (focus, role) = focusedElement() }
        var facts = SecureInput.Facts(flagOn: flagOn, focus: focus ?? .unreadable,
                                      holderPID: nil, holderRunning: false, holderName: nil, holderLineage: [],
                                      holderInFrontBundle: false, frontmostPID: nil)
        if flagOn { fillHolder(&facts) }
        return Reading(verdict: SecureInput.decide(facts), facts: facts, focusedRole: role)
    }

    static func isPasswordContext() -> Bool {
        read().verdict.isPasswordContext
    }

    /// "Code (pid 1283)", "pid 89480 (gone)" or "none reported".
    static func describe(_ pid: Int32?) -> String {
        guard let pid else { return "none reported" }
        guard isRunning(pid) else { return "pid \(pid) (gone)" }
        let name = NSRunningApplication(processIdentifier: pid)?.localizedName
            ?? executablePath(pid).map { ($0 as NSString).lastPathComponent } ?? "?"
        return "\(name) (pid \(pid))"
    }

    /// The holder PID in the IORegistry copy of the session (what `ioreg` shows), for the log.
    static func registryHolderPID() -> Int32? {
        let resources = IORegistryEntryFromPath(kIOMainPortDefault, "IOService:/IOResources")
        guard resources != 0 else { return nil }
        defer { IOObjectRelease(resources) }
        let users = IORegistryEntryCreateCFProperty(resources, "IOConsoleUsers" as CFString, kCFAllocatorDefault, 0)?
            .takeRetainedValue() as? [[String: Any]]
        return users?.lazy.compactMap { ($0[holderKey] as? NSNumber)?.int32Value }.first
    }

    /// kill with signal 0 only asks whether the process exists; EPERM means it does but belongs
    /// to someone else (a system process).
    private static func isRunning(_ pid: Int32) -> Bool {
        kill(pid, 0) == 0 || errno == EPERM
    }

    private static func fillHolder(_ facts: inout SecureInput.Facts) {
        facts.frontmostPID = NSWorkspace.shared.frontmostApplication?.processIdentifier
        let session = CGSessionCopyCurrentDictionary() as? [String: Any]
        guard let pid = (session?[holderKey] as? NSNumber)?.int32Value, pid > 0 else { return }
        facts.holderPID = pid
        facts.holderRunning = isRunning(pid)
        guard facts.holderRunning else { return }
        let path = executablePath(pid)
        facts.holderName = path.map { ($0 as NSString).lastPathComponent }
        facts.holderLineage = lineage(of: pid)
        // Browsers and Electron apps keep their pages in helper processes inside their own bundle,
        // started by launchd rather than by the app, so the parent chain alone would miss them.
        if let path, let bundle = NSWorkspace.shared.frontmostApplication?.bundleURL?.path {
            facts.holderInFrontBundle = path.hasPrefix(bundle + "/")
        }
    }

    private static func executablePath(_ pid: Int32) -> String? {
        var buffer = [CChar](repeating: 0, count: 4 * Int(MAXPATHLEN))
        guard proc_pidpath(pid, &buffer, UInt32(buffer.count)) > 0 else { return nil }
        return String(cString: buffer)
    }

    /// The PID and its parents up to launchd, through sysctl. Bounded, in case of a loop.
    private static func lineage(of pid: Int32) -> [Int32] {
        var chain = [pid]
        var current = pid
        for _ in 0..<16 {
            var info = kinfo_proc()
            var size = MemoryLayout<kinfo_proc>.stride
            var mib: [Int32] = [CTL_KERN, KERN_PROC, KERN_PROC_PID, current]
            guard sysctl(&mib, 4, &info, &size, nil, 0) == 0, size > 0 else { break }
            let parent = info.kp_eproc.e_ppid
            guard parent > 0, !chain.contains(parent) else { break }
            chain.append(parent)
            current = parent
        }
        return chain
    }

    /// When the focused element was last read and what it was. The pill asks on every frame
    /// while live text is up; one cross-process Accessibility call per frame is too many, and a
    /// quarter of a second is quicker than anyone moves to a password field and starts talking.
    private static let fieldCache = OSAllocatedUnfairLock<(at: Double, focus: SecureInput.Focus, role: String?)?>(initialState: nil)
    private static let fieldCacheLife = 0.25
    private static let axLimit: Float = 0.05

    /// Whether the focused element is a password field, and its role. Same reading as
    /// ContextProbe: an element that answers neither role nor subrole counts as unreadable.
    private static func focusedElement() -> (SecureInput.Focus, String?) {
        let now = ProcessInfo.processInfo.systemUptime
        if let cached = fieldCache.withLock({ $0 }), now - cached.at < fieldCacheLife { return (cached.focus, cached.role) }
        var focus = SecureInput.Focus.unreadable
        var role: String?
        let system = AXUIElementCreateSystemWide()
        AXUIElementSetMessagingTimeout(system, axLimit)
        var focused: CFTypeRef?
        if AXUIElementCopyAttributeValue(system, kAXFocusedUIElementAttribute as CFString, &focused) == .success,
           let focused, CFGetTypeID(focused) == AXUIElementGetTypeID() {
            let element = focused as! AXUIElement
            AXUIElementSetMessagingTimeout(element, axLimit)
            var value: CFTypeRef?
            let subrole = AXUIElementCopyAttributeValue(element, kAXSubroleAttribute as CFString, &value) == .success ? value as? String : nil
            role = AXUIElementCopyAttributeValue(element, kAXRoleAttribute as CFString, &value) == .success ? value as? String : nil
            if subrole == kAXSecureTextFieldSubrole { focus = .secure } else if subrole != nil || role != nil { focus = .notSecure }
        }
        let read = (now, focus, role)
        fieldCache.withLock { $0 = read }
        return (focus, role)
    }
}
