// Test list, written before the code:
// - a key the recorder accepts has no refusal line (F5, Control Space, Option A)
// - a bare typing key is refused by name, with the way out (Space, Return; Shift alone does not help)
// - a reserved Command combination is refused as belonging to macOS (Command C, Command Space)
// - Escape is refused with its own reason, with or without modifiers
// - a refusal line is short, ends with a period and holds no long dash
// - what is refused is exactly what `isAllowed` turns down

import AppKit
import Carbon.HIToolbox
import Testing
@testable import DictationApp

// Key names come from the keyboard layout (Text Input Sources), which aborts the process when two
// threads ask at once; on the main actor these tests never run beside each other's lookups.
@MainActor
struct HotkeyRefusalTests {
    private func refusal(_ key: Int, _ modifiers: NSEvent.ModifierFlags = []) -> String? {
        Hotkey.refusal(keyCode: UInt16(key), modifiers: modifiers)
    }

    @Test func acceptedKeysHaveNoLine() {
        #expect(refusal(kVK_F5) == nil)
        #expect(refusal(kVK_Space, .control) == nil)
        #expect(refusal(kVK_ANSI_A, .option) == nil)
    }

    @Test func bareTypingKeys() {
        #expect(refusal(kVK_Space) == "Space alone would stop working in other apps. Add ⌘, ⌥ or ⌃.")
        #expect(refusal(kVK_Return) == "Return alone would stop working in other apps. Add ⌘, ⌥ or ⌃.")
        #expect(refusal(kVK_Space, .shift) == "⇧Space alone would stop working in other apps. Add ⌘, ⌥ or ⌃.")
    }

    @Test func reservedCommandCombinations() {
        #expect(refusal(kVK_Space, .command) == "⌘Space belongs to macOS. Choose another shortcut.")
        #expect(refusal(kVK_ANSI_C, .command)?.hasSuffix("belongs to macOS. Choose another shortcut.") == true)
        #expect(refusal(kVK_ANSI_C, [.command, .option]) == nil)
    }

    @Test func escape() {
        #expect(refusal(kVK_Escape) == "Escape cancels a dictation. Choose another key.")
        #expect(refusal(kVK_Escape, .command) == "Escape cancels a dictation. Choose another key.")
    }

    @Test func linesAreShortAndPlain() {
        let cases: [(Int, NSEvent.ModifierFlags)] = [(kVK_Space, []), (kVK_Tab, .command), (kVK_Escape, []), (kVK_Delete, .shift)]
        for (key, modifiers) in cases {
            let line = refusal(key, modifiers) ?? ""
            #expect(!line.isEmpty && line.count <= 70, "\(line)")
            #expect(line.hasSuffix("."))
            #expect(!line.contains("\u{2014}") && !line.contains("\u{2013}"))
        }
    }

    @Test func agreesWithIsAllowed() {
        for key in [kVK_Space, kVK_Return, kVK_Tab, kVK_ANSI_Q, kVK_F1, kVK_Escape, kVK_LeftArrow] {
            for modifiers: NSEvent.ModifierFlags in [[], .shift, .command, .option, .control, [.command, .shift]] {
                let allowed = Hotkey.isAllowed(keyCode: UInt16(key), modifiers: modifiers)
                #expect((refusal(key, modifiers) == nil) == allowed)
            }
        }
    }
}
