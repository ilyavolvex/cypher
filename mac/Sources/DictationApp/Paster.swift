import AppKit
import Carbon.HIToolbox

/// Puts text into the front app through the clipboard, then gives the clipboard back.
///
/// The transcript is written for this Mac only (so Universal Clipboard does not offer it to other
/// devices) and carries the nspasteboard.org transient and concealed markers, so clipboard
/// managers neither record nor show it.
@MainActor
final class Paster {
    /// Why a paste could not be performed.
    enum Blocker: Equatable {
        /// Without Accessibility the app may not post keystrokes. The only reason a paste is not
        /// attempted: secure input never refuses it (the user held the key and spoke on purpose,
        /// and password managers type into password fields the same way).
        case noAccessibility

        var message: String {
            switch self {
            case .noAccessibility: "Allow Accessibility to paste. The text is on the clipboard."
            }
        }
    }

    enum Outcome: Equatable {
        case pasted
        /// The text was left on the clipboard for the user to paste by hand.
        case copiedOnly(Blocker)
    }

    /// Stamped on the Command V this app posts, so the app's own key watchers can tell it from
    /// keys the user presses ("CYPH" in ASCII).
    static let syntheticEventMarker: Int64 = 0x4359_5048

    static let transientType = NSPasteboard.PasteboardType("org.nspasteboard.TransientType")
    static let concealedType = NSPasteboard.PasteboardType("org.nspasteboard.ConcealedType")

    /// Apps read the clipboard asynchronously after Command V; this is how long they get before
    /// the user's clipboard comes back.
    static let restoreDelay: Duration = .milliseconds(600)

    /// Pending live proof that a synthetic Command V lands while secure input is on. Until then a
    /// paste made with the flag on leaves the transcript on the clipboard instead of putting the
    /// user's clipboard back, so a paste that did not land costs one Command V by hand. Set to
    /// false once the owner's live test shows the paste arrives.
    static let keepTranscriptUnderSecureInput = true

    private let pasteboard: NSPasteboard
    private let blocker: @MainActor () -> Blocker?
    private let sendPaste: @MainActor () -> Void
    /// Clipboard contents from before our first paste, waiting to be put back.
    private var saved: [NSPasteboardItem]?
    private var restoreTask: Task<Void, Never>?

    /// The defaults are the real system; tests pass a private pasteboard and stand-ins.
    init(pasteboard: NSPasteboard = .general,
         blocker: @escaping @MainActor () -> Blocker? = Paster.systemBlocker,
         sendPaste: @escaping @MainActor () -> Void = Paster.sendCommandV) {
        self.pasteboard = pasteboard
        self.blocker = blocker
        self.sendPaste = sendPaste
    }

    /// True while the user's clipboard is still waiting to be put back.
    var hasPendingRestore: Bool { saved != nil }

    /// `clipboardText` is what stays on the clipboard when the paste is impossible, if it differs
    /// from what would have been pasted (the dictation without its trailing space).
    /// `secureInputOn`: this take is in a password context (`SecureInputCheck.Reading.
    /// keepsTranscriptOnClipboard`), not merely the system flag, which a background app can hold.
    /// The paste is attempted either way; see `keepTranscriptUnderSecureInput` for what happens after.
    func paste(_ text: String, clipboardText: String? = nil, secureInputOn: Bool = false) -> Outcome {
        if let blocker = blocker() {
            // The user has to paste by hand, so the transcript must stay on the clipboard: a later
            // restore would take it away. The clipboard from before is replaced, as with any copy.
            restoreTask?.cancel()
            restoreTask = nil
            saved = nil
            put(clipboardText ?? text)
            return .copiedOnly(blocker)
        }

        if secureInputOn && Self.keepTranscriptUnderSecureInput {
            // The transcript stays on the clipboard after the attempt, and an earlier restore
            // still waiting is dropped, or it would take the transcript away.
            restoreTask?.cancel()
            restoreTask = nil
            saved = nil
            put(text)
            sendPaste()
            return .pasted
        }

        // Keep the user's clipboard only once, even if dictations come in quick succession.
        restoreTask?.cancel()
        if saved == nil { saved = snapshot() }
        put(text)
        let ourChange = pasteboard.changeCount
        sendPaste()

        restoreTask = Task { [weak self] in
            try? await Task.sleep(for: Self.restoreDelay)
            guard !Task.isCancelled else { return }
            self?.restore(ifUnchangedSince: ourChange)
        }
        return .pasted
    }

    /// Waits for a pending restore, so the user's clipboard is back before the app quits. The
    /// full delay is kept: restoring early could make the target app paste the old contents.
    func finishRestore() async {
        await restoreTask?.value
    }

    private func restore(ifUnchangedSince change: Int) {
        // If something else changed the clipboard meanwhile, that newer content wins.
        if pasteboard.changeCount == change, let saved {
            pasteboard.clearContents()
            // A secret a password manager put there (it marks it concealed) is not handed back:
            // the manager clears it after a while by watching for its own change, and a restore
            // would leave it behind for good. The clipboard stays empty instead.
            if !saved.contains(where: { $0.types.contains(Self.concealedType) }) {
                pasteboard.writeObjects(saved)
            }
        }
        saved = nil
        restoreTask = nil
    }

    private func put(_ text: String) {
        // Clears the clipboard and keeps the new contents off Universal Clipboard.
        pasteboard.prepareForNewContents(with: .currentHostOnly)
        pasteboard.setString(text, forType: .string)
        pasteboard.setData(Data(), forType: Self.transientType)
        pasteboard.setData(Data(), forType: Self.concealedType)
    }

    /// A deep copy of every item and type on the clipboard.
    private func snapshot() -> [NSPasteboardItem] {
        (pasteboard.pasteboardItems ?? []).map { item in
            let copy = NSPasteboardItem()
            for type in item.types {
                if let data = item.data(forType: type) { copy.setData(data, forType: type) }
            }
            return copy
        }
    }

    static func systemBlocker() -> Blocker? {
        AXIsProcessTrusted() ? nil : .noAccessibility
    }

    static func sendCommandV() {
        let source = CGEventSource(stateID: .privateState)
        let key = Hotkey.pasteKeyCode
        let down = CGEvent(keyboardEventSource: source, virtualKey: key, keyDown: true)
        let up = CGEvent(keyboardEventSource: source, virtualKey: key, keyDown: false)
        for event in [down, up] {
            // Set flags explicitly so a modifier still held (like the hotkey) cannot turn this into another shortcut.
            event?.flags = .maskCommand
            event?.setIntegerValueField(.eventSourceUserData, value: syntheticEventMarker)
            event?.post(tap: .cgSessionEventTap)
        }
    }
}
