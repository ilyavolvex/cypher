import AppKit
import Carbon.HIToolbox

/// The hold-to-talk shortcut: either one modifier key on its own (Fn, Right Option, ...) or a
/// normal key with optional modifiers (for example F5 or Control Space).
struct Hotkey: Codable, Equatable, Sendable {
    var keyCode: UInt16
    /// Required modifiers for a normal key, as NSEvent.ModifierFlags raw value. Zero for modifier-only keys.
    var modifiers: UInt = 0

    static let fn = Hotkey(keyCode: UInt16(kVK_Function))
    static let rightOption = Hotkey(keyCode: UInt16(kVK_RightOption))

    /// Modifier keys that can be a shortcut on their own, with the device-specific flag bit that
    /// tells left and right apart in a flagsChanged event.
    static let modifierKeys: [UInt16: (name: String, symbol: String, mask: UInt64)] = [
        UInt16(kVK_Function): ("fn", "fn", CGEventFlags.maskSecondaryFn.rawValue),
        UInt16(kVK_RightOption): ("Right Option", "⌥", 0x40),
        UInt16(kVK_Option): ("Left Option", "⌥", 0x20),
        UInt16(kVK_RightCommand): ("Right Command", "⌘", 0x10),
        UInt16(kVK_Command): ("Left Command", "⌘", 0x08),
        UInt16(kVK_RightControl): ("Right Control", "⌃", 0x2000),
        UInt16(kVK_Control): ("Left Control", "⌃", 0x01),
        UInt16(kVK_RightShift): ("Right Shift", "⇧", 0x04),
        UInt16(kVK_Shift): ("Left Shift", "⇧", 0x02),
    ]

    var isModifierOnly: Bool { Self.modifierKeys[keyCode] != nil }

    /// The modifiers that matter for matching a normal key.
    static let relevantModifiers: NSEvent.ModifierFlags = [.command, .option, .control, .shift]

    var modifierFlags: NSEvent.ModifierFlags { NSEvent.ModifierFlags(rawValue: modifiers).intersection(Self.relevantModifiers) }

    /// Name for sentences, such as "Hold fn and speak". Apple prints "fn" on the key, so it is
    /// written that way wherever the key is named.
    var name: String {
        if let key = Self.modifierKeys[keyCode] { return key.name }
        return symbolPrefix + Self.keyName(keyCode)
    }

    /// Parts for drawing as keycaps, for example ["⌃", "Space"].
    var keycaps: [String] {
        if let key = Self.modifierKeys[keyCode] {
            return key.symbol == "fn" ? ["fn"] : [key.symbol + " " + key.name]
        }
        var caps: [String] = []
        let flags = modifierFlags
        if flags.contains(.control) { caps.append("⌃") }
        if flags.contains(.option) { caps.append("⌥") }
        if flags.contains(.shift) { caps.append("⇧") }
        if flags.contains(.command) { caps.append("⌘") }
        caps.append(Self.keyName(keyCode))
        return caps
    }

    private var symbolPrefix: String {
        let flags = modifierFlags
        var s = ""
        if flags.contains(.control) { s += "⌃" }
        if flags.contains(.option) { s += "⌥" }
        if flags.contains(.shift) { s += "⇧" }
        if flags.contains(.command) { s += "⌘" }
        return s
    }

    private static let functionKeys: Set<Int> = [
        kVK_F1, kVK_F2, kVK_F3, kVK_F4, kVK_F5, kVK_F6, kVK_F7, kVK_F8, kVK_F9, kVK_F10,
        kVK_F11, kVK_F12, kVK_F13, kVK_F14, kVK_F15, kVK_F16, kVK_F17, kVK_F18, kVK_F19, kVK_F20,
    ]

    /// Whether a normal key pressed in the shortcut recorder may become the shortcut. The monitor
    /// swallows the shortcut key everywhere, so a key used for typing (Space, Return, Tab, a
    /// letter or digit, also with only Shift) would stop working in every app; only the function
    /// keys may stand alone. Escape is never allowed: it cancels a dictation.
    static func isAllowed(keyCode: UInt16, modifiers: NSEvent.ModifierFlags) -> Bool {
        if Int(keyCode) == kVK_Escape { return false }
        if functionKeys.contains(Int(keyCode)) { return true }
        let held = modifiers.intersection(relevantModifiers)
        // Command alone with one of these belongs to macOS and to every app's Edit menu. The
        // monitor swallows the shortcut everywhere, so recording Command C would remove Copy
        // from the whole system.
        if held == .command, systemCommandKeys.contains(Int(keyCode)) { return false }
        return !held.subtracting(.shift).isEmpty
    }

    private static let systemCommandKeys: Set<Int> = [
        kVK_ANSI_C, kVK_ANSI_V, kVK_ANSI_X, kVK_ANSI_Z, kVK_ANSI_A, kVK_ANSI_Q, kVK_ANSI_W,
        kVK_Tab, kVK_Space, kVK_ANSI_Comma,
    ]

    private static let specialKeys: [Int: String] = [
        kVK_Space: "Space", kVK_Return: "Return", kVK_Tab: "Tab", kVK_Delete: "Delete",
        kVK_ForwardDelete: "Forward Delete", kVK_Home: "Home", kVK_End: "End",
        kVK_PageUp: "Page Up", kVK_PageDown: "Page Down", kVK_LeftArrow: "←", kVK_RightArrow: "→",
        kVK_UpArrow: "↑", kVK_DownArrow: "↓", kVK_CapsLock: "Caps Lock",
        kVK_F1: "F1", kVK_F2: "F2", kVK_F3: "F3", kVK_F4: "F4", kVK_F5: "F5", kVK_F6: "F6",
        kVK_F7: "F7", kVK_F8: "F8", kVK_F9: "F9", kVK_F10: "F10", kVK_F11: "F11", kVK_F12: "F12",
        kVK_F13: "F13", kVK_F14: "F14", kVK_F15: "F15", kVK_F16: "F16", kVK_F17: "F17",
        kVK_F18: "F18", kVK_F19: "F19", kVK_F20: "F20",
    ]

    /// Readable name of a key in the current keyboard layout.
    static func keyName(_ keyCode: UInt16) -> String {
        if let special = specialKeys[Int(keyCode)] { return special }
        return character(for: keyCode)?.uppercased() ?? "Key \(keyCode)"
    }

    /// The character a key types in the current layout, without modifiers.
    static func character(for keyCode: UInt16) -> String? {
        guard let source = TISCopyCurrentKeyboardLayoutInputSource()?.takeRetainedValue(),
              let raw = TISGetInputSourceProperty(source, kTISPropertyUnicodeKeyLayoutData) else { return nil }
        let data = Unmanaged<CFData>.fromOpaque(raw).takeUnretainedValue() as Data
        return data.withUnsafeBytes { buffer -> String? in
            guard let layout = buffer.baseAddress?.assumingMemoryBound(to: UCKeyboardLayout.self) else { return nil }
            var deadKeys: UInt32 = 0
            var chars = [UniChar](repeating: 0, count: 4)
            var length = 0
            let status = UCKeyTranslate(layout, keyCode, UInt16(kUCKeyActionDisplay), 0, UInt32(LMGetKbdType()),
                                        OptionBits(kUCKeyTranslateNoDeadKeysBit), &deadKeys, chars.count, &length, &chars)
            guard status == noErr, length > 0 else { return nil }
            let s = String(utf16CodeUnits: chars, count: length)
            return s.trimmingCharacters(in: .whitespacesAndNewlines).isEmpty ? nil : s
        }
    }

    /// The key code that types "v" in the current layout, so Command V pastes on Dvorak or AZERTY too.
    /// Asked on every Command key the user presses (to tell our own paste apart), so the search
    /// over up to 128 keys runs once per layout and is remembered by the layout's id.
    @MainActor static var pasteKeyCode: CGKeyCode {
        let layout = currentLayoutID()
        if let cached = pasteKeyCache, cached.layout == layout { return cached.code }
        var found = CGKeyCode(kVK_ANSI_V)
        for code in UInt16(0)..<128 where character(for: code) == "v" {
            found = CGKeyCode(code)
            break
        }
        pasteKeyCache = (layout, found)
        return found
    }

    @MainActor private static var pasteKeyCache: (layout: String, code: CGKeyCode)?

    /// The id of the keyboard layout in use, such as "com.apple.keylayout.Dvorak".
    private static func currentLayoutID() -> String {
        guard let source = TISCopyCurrentKeyboardLayoutInputSource()?.takeRetainedValue(),
              let raw = TISGetInputSourceProperty(source, kTISPropertyInputSourceID) else { return "" }
        return Unmanaged<CFString>.fromOpaque(raw).takeUnretainedValue() as String
    }
}

/// What the system does when the Globe (Fn) key is pressed on its own. If that is anything but
/// "Do Nothing", holding Fn for dictation would also open the emoji picker or Apple's dictation.
enum GlobeKeySetting {
    /// Raw value of "Press Globe key to" (Keyboard settings). 0 means Do Nothing.
    static var usage: Int? {
        // Another app's preferences are cached per process; without this the setup step would
        // not notice the change the user just made in Keyboard settings.
        CFPreferencesAppSynchronize("com.apple.HIToolbox" as CFString)
        return CFPreferencesCopyAppValue("AppleFnUsageType" as CFString, "com.apple.HIToolbox" as CFString) as? Int
    }

    /// True when Fn alone triggers a system action. An unset value means the macOS default,
    /// which on current Macs is Show Emoji & Symbols or Change Input Source.
    static var conflicts: Bool { (usage ?? 1) != 0 }

    static func openKeyboardSettings() {
        NSWorkspace.shared.open(URL(string: "x-apple.systempreferences:com.apple.Keyboard-Settings.extension")!)
    }
}
