import AppKit
import Carbon.HIToolbox
import SwiftUI

/// Shows the shortcut as keycaps; click it, then press a single modifier key (released on its own),
/// a function key, or a key combination (see `Hotkey.isAllowed`). Escape cancels.
struct HotkeyRecorder: View {
    let hotkey: Hotkey
    let onChange: (Hotkey) -> Void
    var onListening: (Bool) -> Void = { _ in }
    /// Called with one short line when a key is turned down, and with nil when that line should
    /// go: on the next key that is accepted, and when the recorder stops listening.
    var onRefusal: (String?) -> Void = { _ in }
    /// Development renders show the listening state without a key press.
    var previewListening = false

    @State private var listening = false
    @State private var monitor: Any?
    @State private var pendingModifier: UInt16?
    @State private var hovering = false

    var body: some View {
        let active = listening || previewListening
        let shape = RoundedRectangle(cornerRadius: Grid.controlRadius, style: .continuous)
        Button(action: toggle) {
            HStack(spacing: 4) {
                if active {
                    Text("Press a key")
                        .font(.system(size: 12, weight: .medium))
                        .foregroundStyle(Ink.secondary)
                } else {
                    ForEach(hotkey.keycaps, id: \.self) { Keycap(label: $0) }
                }
            }
            .padding(.horizontal, 5)
            .frame(minWidth: 72, minHeight: 28)
            .background(shape.fill(Ink.white(hovering || active ? 0.09 : 0.05)))
            // Listening is shown by a bright white edge, never by the system accent.
            .hairlineBorder(shape, active ? 0.75 : 0.11)
            .contentShape(shape)
            .whiteFocusRing(shape)
        }
        .buttonStyle(.plain)
        .onHover { hovering = $0 }
        .accessibilityLabel("Shortcut: \(hotkey.name)")
        .accessibilityHint("Click, then press a new shortcut")
        .onDisappear(perform: stop)
        // The recorder only hears keys while its window is key. Clicking away must not leave the
        // shortcut paused (and dictation off) until the user comes back.
        .onReceive(NotificationCenter.default.publisher(for: NSWindow.didResignKeyNotification)) { _ in
            if listening { stop() }
        }
    }

    private func toggle() { listening ? stop() : start() }

    private func start() {
        listening = true
        pendingModifier = nil
        onRefusal(nil)
        onListening(true)
        monitor = NSEvent.addLocalMonitorForEvents(matching: [.keyDown, .flagsChanged]) { event in
            handle(event)
            return nil // the recorder owns every key while listening
        }
    }

    private func stop() {
        if let monitor { NSEvent.removeMonitor(monitor) }
        monitor = nil
        if listening {
            onListening(false)
            onRefusal(nil)
        }
        listening = false
    }

    private func handle(_ event: NSEvent) {
        let flags = event.modifierFlags.intersection(Hotkey.relevantModifiers)
        if event.type == .keyDown {
            if event.keyCode == UInt16(kVK_Escape) && flags.isEmpty { stop(); return }
            // A refused key says why, in the row, and the recorder keeps listening. No beep: the
            // line is the feedback, and VoiceOver reads it out.
            if let reason = Hotkey.refusal(keyCode: event.keyCode, modifiers: flags) {
                onRefusal(reason)
                AccessibilityNotification.Announcement(reason).post()
                return
            }
            onChange(Hotkey(keyCode: event.keyCode, modifiers: flags.rawValue))
            stop()
            return
        }
        // flagsChanged: a modifier pressed and released alone becomes the shortcut.
        guard let key = Hotkey.modifierKeys[event.keyCode] else { return }
        let isDown = UInt64(event.modifierFlags.rawValue) & key.mask != 0
        if isDown {
            let othersDown = Hotkey.modifierKeys.values.contains { $0.mask != key.mask && UInt64(event.modifierFlags.rawValue) & $0.mask != 0 }
            pendingModifier = othersDown ? nil : event.keyCode
        } else if pendingModifier == event.keyCode {
            onChange(Hotkey(keyCode: event.keyCode))
            stop()
        }
    }
}

extension Hotkey {
    /// Why the recorder turns a key down, as one short line for the user; nil when the key may
    /// become the shortcut. The rules themselves are in `isAllowed`; this only names which one hit.
    static func refusal(keyCode: UInt16, modifiers: NSEvent.ModifierFlags) -> String? {
        guard !isAllowed(keyCode: keyCode, modifiers: modifiers) else { return nil }
        if Int(keyCode) == kVK_Escape { return "Escape cancels a dictation. Choose another key." }
        let held = modifiers.intersection(relevantModifiers)
        let name = Hotkey(keyCode: keyCode, modifiers: held.rawValue).name
        // With Command, Option or Control held, the only keys turned down are the reserved ones.
        if !held.subtracting(.shift).isEmpty { return "\(name) belongs to macOS. Choose another shortcut." }
        return "\(name) alone would stop working in other apps. Add ⌘, ⌥ or ⌃."
    }
}

/// A small key label: a raised white tile with a hairline edge.
struct Keycap: View {
    let label: String

    var body: some View {
        let shape = RoundedRectangle(cornerRadius: 4.5, style: .continuous)
        Text(label)
            .font(.system(size: 11.5, weight: .medium))
            .foregroundStyle(Ink.text)
            .padding(.horizontal, 6)
            .frame(minWidth: 22, minHeight: 20)
            .background(shape.fill(Ink.white(0.1)))
            .hairlineBorder(shape, 0.16)
    }
}
