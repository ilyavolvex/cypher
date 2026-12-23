import DictationCore
import Foundation
import Observation
import Carbon

/// User preferences, stored in UserDefaults.
@MainActor @Observable
package final class Settings {
    private let defaults: UserDefaults

    var hotkey: Hotkey { didSet { save(hotkey, "hotkey") } }
    var playSounds: Bool { didSet { defaults.set(playSounds, forKey: "playSounds") } }
    /// Core Audio UID of the chosen microphone; nil follows the system default.
    var microphoneUID: String? { didSet { defaults.set(microphoneUID, forKey: "microphoneUID") } }
    /// The chosen microphone's name as it was when picked, so the window can still say which
    /// one it is while it is unplugged. nil for Automatic and for a choice made by an older build.
    var microphoneName: String? { didSet { defaults.set(microphoneName, forKey: "microphoneName") } }
    /// Drop hesitation sounds such as "uh" and "um", and accidental repeats ("I I"), from the text.
    /// The key keeps its first name so the choice survives the update.
    var removeFillers: Bool { didSet { defaults.set(removeFillers, forKey: "removeFillers") } }
    /// Drop verbal fillers ("you know", "I mean") where commas set them apart. Off by default.
    var removeVerbalFillers: Bool { didSet { defaults.set(removeVerbalFillers, forKey: "removeVerbalFillers") } }
    /// Show the words above the pill while speaking (display only; the pasted text is the same
    /// either way). Off by default: with it off no preview work runs at all.
    var showLiveText: Bool { didSet { defaults.set(showLiveText, forKey: "showLiveText") } }
    /// The languages the user speaks, never empty. With one, every dictation is held to its
    /// alphabet; with several, each dictation is decoded per alphabet and the spoken one is kept.
    var languages: [DictationLanguage] { didSet { defaults.set(languages.map(\.rawValue), forKey: "languages") } }
    /// The user chose in setup to keep fn although macOS also reacts to the Globe key. Setup then
    /// stops asking; the note in General stays.
    var globeKeySkipped: Bool { didSet { defaults.set(globeKeySkipped, forKey: "globeKeySkipped") } }
    /// The fn key has reached the app at least once, so this keyboard has one that macOS sees.
    /// Until then the app hints that another shortcut may be needed.
    var fnKeySeen: Bool { didSet { if fnKeySeen != oldValue { defaults.set(fnKeySeen, forKey: "fnKeySeen") } } }
    /// Every setup step was done at some point, in this run or an earlier one. A later launch is
    /// then a returning user's: quiet, with time for a state to settle before setup opens. The key
    /// name is the one early builds already wrote, so their users count as returning too.
    var onboardingDone: Bool { didSet { if onboardingDone != oldValue { defaults.set(onboardingDone, forKey: "onboardingDone") } } }

    package init(defaults: UserDefaults = .standard) {
        self.defaults = defaults
        hotkey = (defaults.data(forKey: "hotkey")).flatMap { try? JSONDecoder().decode(Hotkey.self, from: $0) } ?? .fn
        playSounds = defaults.object(forKey: "playSounds") as? Bool ?? true
        microphoneUID = defaults.string(forKey: "microphoneUID")
        microphoneName = defaults.string(forKey: "microphoneName")
        removeFillers = defaults.object(forKey: "removeFillers") as? Bool ?? true
        removeVerbalFillers = defaults.bool(forKey: "removeVerbalFillers")
        showLiveText = defaults.bool(forKey: "showLiveText")
        globeKeySkipped = defaults.bool(forKey: "globeKeySkipped")
        fnKeySeen = defaults.bool(forKey: "fnKeySeen")
        onboardingDone = defaults.bool(forKey: "onboardingDone")
        // The single "language" setting of early versions is read once to seed the list and left
        // in place, so going back to an older version keeps working.
        languages = LanguageSelection.load(stored: defaults.stringArray(forKey: "languages"),
                                           legacy: defaults.string(forKey: "language"),
                                           preferred: Locale.preferredLanguages,
                                           keyboards: KeyboardLanguages.enabled())
        defaults.set(languages.map(\.rawValue), forKey: "languages")
    }

    private func save(_ value: some Encodable, _ key: String) {
        defaults.set(try? JSONEncoder().encode(value), forKey: key)
    }
}

/// Languages of the keyboard input sources the user has turned on (for example Russian next to ABC).
enum KeyboardLanguages {
    static func enabled() -> [String] {
        let filter = [kTISPropertyInputSourceCategory as String: kTISCategoryKeyboardInputSource as String] as CFDictionary
        guard let list = TISCreateInputSourceList(filter, false)?.takeRetainedValue() as? [TISInputSource] else { return [] }
        return list.flatMap { source -> [String] in
            guard let pointer = TISGetInputSourceProperty(source, kTISPropertyInputSourceLanguages) else { return [] }
            let languages = Unmanaged<CFArray>.fromOpaque(pointer).takeUnretainedValue() as? [String] ?? []
            // The first language is the layout's own; the rest are languages it can also type.
            return languages.prefix(1).map { $0 }
        }
    }
}
