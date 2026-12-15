import Foundation

/// Removes pure hesitation sounds ("uh", "um", "э-э", "öö") that stand alone as words, and tidies
/// the punctuation the removal leaves behind. Text without a filler comes back byte for byte.
///
/// What counts as a filler depends on the language: "um" is a hesitation in English but the
/// article in Portuguese and a preposition in German, "er" is a hesitation in English but "he" in
/// German and "there" in Dutch. Each language has its own list, and a sound that is a real word in
/// any language the take may be in is never removed.
public enum Fillers {
    // Regex fragments. Repeated letters cover stretched spellings ("ummm"). "err" (a real verb)
    // and a single "ö" are deliberately not matched.
    static let uh = "u+h+", um = "u+m+", uhm = "u+h+m+", er = "er", erm = "e+r+m+"
    static let hmm = "h+m+", mm = "m{2,}", mhm = "m+h+m+"
    static let finnishOo = "ö{2,}"

    /// Hesitation spellings the engine writes in Latin text, whatever the language.
    static let latin = [uh, um, uhm, er, erm, hmm, mm, mhm]
    static let cyrillic = ["э+(?:-э+)*", "э+м+", "м{2,}", "м+-м+"]

    /// The hesitation sounds of one language, before real words of other languages are taken out.
    static func own(_ language: DictationLanguage) -> [String] {
        // A Cyrillic take can keep English terms in Latin letters (see LanguageChoice.outputText),
        // so Cyrillic languages also get the Latin list. None of its sounds is a Cyrillic word.
        var list = language.script == .cyrillic ? cyrillic + latin : latin
        switch language {
        case .finnish: list += [finnishOo, "ö+h+", "ö+m+"]
        case .german: list += ["ä+h+", "ä+h+m+", "ö+h+m+"]
        default: break
        }
        return list
    }

    /// Fillers that are real, common words in a language.
    static func realWords(_ language: DictationLanguage) -> Set<String> {
        switch language {
        case .german: [um, er]                  // "um" around, at; "er" he
        case .dutch: [er]                       // there
        case .danish, .swedish: [er]            // is, are / you, your
        case .portuguese: [um]                  // a, one
        case .czech, .slovak, .slovenian, .croatian: [um] // mind
        case .estonian: [finnishOo]             // "öö" is night
        default: []
        }
    }

    /// The fillers removed when the take may be in any of `languages`: every language's own
    /// sounds, minus those that are a real word in at least one of them.
    static func removable(for languages: [DictationLanguage]) -> [String] {
        let blocked = Set(languages.flatMap(realWords))
        var seen = Set<String>()
        return languages.flatMap(own).filter { !blocked.contains($0) && seen.insert($0).inserted }
    }

    /// The languages a take may be in. The engine only tells alphabets apart, so every selected
    /// language of the decided alphabet stays a candidate; with one selected language of that
    /// alphabet the language is known. `decided` is nil when the selection has one alphabet.
    public static func candidates(selection: [DictationLanguage], decided: DictationLanguage?) -> [DictationLanguage] {
        guard let decided else { return selection }
        let same = selection.filter { $0.script == decided.script }
        return same.isEmpty ? [decided] : same
    }

    /// "ah" is often an exclamation, so it only counts as a filler when it stands between commas
    /// or opens a sentence followed by a comma.
    private static let ah = "a+h+"

    private static func word(_ core: String) -> String {
        // Not inside a longer word, not hyphenated ("uh-oh"), not quoted ("hmmm" said on purpose).
        "(?<![\\p{L}\\p{N}'\u{2019}\"\u{201C}\u{00AB}\u{2018}-])(?:" + core + ")(?![\\p{L}\\p{N}'\u{2019}\"\u{201D}\u{00BB}-])"
    }

    /// Removes the fillers of `languages`, the languages the take may be in (see `candidates`).
    public static func remove(from text: String, languages: [DictationLanguage]) -> String {
        let patterns = removable(for: languages)
        guard !patterns.isEmpty else { return text }
        let filler = word(patterns.joined(separator: "|"))
        let fillerOrAh = word((patterns + [ah]).joined(separator: "|"))
        guard text.range(of: filler, options: [.regularExpression, .caseInsensitive]) != nil
                || text.range(of: ",\\s*" + word(ah) + "\\s*,", options: [.regularExpression, .caseInsensitive]) != nil
                || text.range(of: "(?:^|[.!?]\\s+)" + word(ah) + "\\s*,", options: [.regularExpression, .caseInsensitive]) != nil
        else { return text }

        let run = fillerOrAh + "(?:\\s*,?\\s*" + fillerOrAh + ")*"
        var s = text
        // ", um," keeps one comma: the speaker may have meant one there.
        s = replace(s, ",\\s*" + run + "\\s*,", ",")
        // A sentence that is nothing but fillers ("Uh.") goes entirely.
        // ("Ah!" alone is an exclamation and stays.)
        let pureRun = filler + "(?:\\s*,?\\s*" + filler + ")*"
        s = replace(s, "(^|[.!?]\\s+)" + pureRun + "\\s*[.!?]+\\s*", "$1")
        // A sentence opening with fillers loses them and their comma.
        // "ah" only counts here when a comma follows it.
        s = replace(s, "(^|[.!?]\\s+)" + run + "\\s*,\\s*", "$1")
        s = replace(s, "(^|[.!?]\\s+)" + pureRun + "\\s*,?\\s*", "$1")
        // Any other filler, mid or end of sentence ("ah" stays here: it may be a real word).
        s = replace(s, "\\s*" + filler, "")

        // Tidy what the removal left behind.
        s = replace(s, "\\s+([,.;:!?])", "$1")          // "go ." -> "go."
        s = replace(s, ",(?:\\s*,)+", ",")               // ", ," -> ","
        s = replace(s, ",\\s*([.!?])", "$1")             // "go, ." -> "go."
        s = replace(s, "([.!?])\\s+[.!?,;]+(?=\\s|$)", "$1") // a sentence that was only "Uh."
        s = replace(s, "^[\\s,;.!?]+", "")                // leftovers at the very start
        s = replace(s, " {2,}", " ")
        s = s.trimmingCharacters(in: .whitespaces)
        guard s.contains(where: { $0.isLetter || $0.isNumber }) else { return "" }
        return TextTidy.capitalizeSentences(s)
    }

    private static func replace(_ s: String, _ pattern: String, _ template: String) -> String {
        s.replacingOccurrences(of: pattern, with: template, options: [.regularExpression, .caseInsensitive])
    }
}
