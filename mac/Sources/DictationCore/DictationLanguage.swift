import Foundation

/// A language the user speaks. Parakeet v3 is multilingual and, left alone, sometimes writes
/// English speech in Cyrillic letters or Russian speech in Latin letters. A language hint makes
/// the engine prefer tokens in that language's alphabet (Latin, Cyrillic or Greek). The raw
/// values are the engine's language codes. The list is the 25 languages the model was trained
/// on. The engine's hint also accepts Bosnian, Belarusian and Serbian, but only as alphabets:
/// the model has no training in them, so they are not offered (an engine test checks both).
public enum DictationLanguage: String, CaseIterable, Sendable, Codable {
    case english = "en"
    case bulgarian = "bg"
    case croatian = "hr"
    case czech = "cs"
    case danish = "da"
    case dutch = "nl"
    case estonian = "et"
    case finnish = "fi"
    case french = "fr"
    case german = "de"
    case greek = "el"
    case hungarian = "hu"
    case italian = "it"
    case latvian = "lv"
    case lithuanian = "lt"
    case maltese = "mt"
    case polish = "pl"
    case portuguese = "pt"
    case romanian = "ro"
    case russian = "ru"
    case slovak = "sk"
    case slovenian = "sl"
    case spanish = "es"
    case swedish = "sv"
    case ukrainian = "uk"

    public enum Script: String, Sendable { case latin, cyrillic, greek }

    /// The alphabet the engine's hint keeps the text in.
    public var script: Script {
        switch self {
        case .russian, .ukrainian, .bulgarian: .cyrillic
        case .greek: .greek
        default: .latin
        }
    }

    public var name: String { String(describing: self).capitalized }

    /// English on top, the rest alphabetically.
    public static let pickerOrder: [DictationLanguage] =
        [.english] + allCases.filter { $0 != .english }.sorted { $0.name < $1.name }

    /// The language for a locale identifier such as "ru-FI" or "en_GB", if the engine supports it.
    public init?(locale identifier: String) {
        let code = Locale(identifier: identifier).language.languageCode?.identifier ?? ""
        self.init(rawValue: code)
    }
}

/// The set of languages the user speaks, stored as engine codes.
public enum LanguageSelection {
    /// Reads the stored selection, or builds the first one.
    ///
    /// `stored` is the multi-language setting; when it holds at least one known code it is used as
    /// is. Otherwise (a fresh install, or the update from the single Language setting) the
    /// selection is English, the old single choice if it named a language, and every supported
    /// language among the system's preferred languages and keyboard input sources: a Mac set up
    /// with Russian in either clearly belongs to someone who speaks it.
    public static func load(stored: [String]?, legacy: String?, preferred: [String], keyboards: [String]) -> [DictationLanguage] {
        let known = (stored ?? []).compactMap(DictationLanguage.init(rawValue:))
        if !known.isEmpty { return ordered(known) }
        var picked: [DictationLanguage] = [.english]
        if let legacy, let old = DictationLanguage(rawValue: legacy) { picked.append(old) }
        picked += (preferred + keyboards).compactMap(DictationLanguage.init(locale:))
        return ordered(picked)
    }

    /// Picker order without duplicates, so "the first selected language" is stable.
    public static func ordered(_ languages: some Sequence<DictationLanguage>) -> [DictationLanguage] {
        let set = Set(languages)
        return DictationLanguage.pickerOrder.filter(set.contains)
    }

    /// One decode per alphabet: the engine's hint only filters by alphabet, so English and
    /// German, for example, decode identically and one Latin decode serves both. The language
    /// kept for an alphabet is the first selected one that uses it.
    public static func decodes(for selection: [DictationLanguage]) -> [DictationLanguage] {
        var seen = Set<DictationLanguage.Script>()
        return ordered(selection).filter { seen.insert($0.script).inserted }
    }

    /// Selected languages that share an alphabet with an earlier selected one, so they cannot be
    /// told apart from it. Empty in the common case.
    public static func indistinguishable(in selection: [DictationLanguage]) -> [[DictationLanguage]] {
        let groups = Dictionary(grouping: ordered(selection), by: \.script)
        return groups.values.filter { $0.count > 1 }.map { ordered($0) }.sorted { $0[0].name < $1[0].name }
    }
}
