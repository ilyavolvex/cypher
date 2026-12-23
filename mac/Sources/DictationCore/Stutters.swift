import Foundation

/// Removes accidental repeats: a word or a phrase of two or three words said twice or more in a
/// row ("I I think", "I must, I must check"). The first copy is kept with its casing, so a
/// capitalised sentence start or a dictionary spelling survives; punctuation after the last copy
/// stays where it was.
///
/// Repeats are only collapsed within one clause: copies may be separated by spaces and at most
/// one comma, so a ".", "?", "!", ":", ";" or a line break between them always blocks ("No. No,
/// wait." stays). Tokens with digits are never part of a repeat ("5 5", "20 20"), nothing inside
/// quotation marks is touched, and single words people double on purpose or by grammar ("had
/// had", "that that", "very very", "да да") are kept. Text without a repeat comes back unchanged.
public enum Stutters {
    /// One word: letters and apostrophes only, so a token with a digit never matches.
    static let word = "[\\p{L}'\u{2019}]+"
    /// Not directly after or before another word character or a hyphen ("что что-то" is no repeat).
    static let before = "(?<![\\p{L}\\p{N}'\u{2019}-])"
    static let after = "(?![\\p{L}\\p{N}'\u{2019}-])"
    /// Between two copies: spaces with at most one comma. Never a newline or another mark.
    static let gap = "[ \\t]*,?[ \\t]+"

    /// Single words doubled on purpose (emphasis, laughter, sounds) or by grammar. A repeated
    /// phrase of two or three words is a stutter unless every word of it is listed here ("no no no
    /// no"). "can" is deliberately not listed: "I can can do it" is a stutter.
    static let latinDoubles: Set<String> = [
        "had", "that", "very", "really", "so", "no", "yes", "ha", "bye", "blah", "fifty", "night", "tap",
        "knock", "boom", "tsk", "tut", "la", "na", "ma", "pa", "cha",
        "much", "many", "long", "far", "way", "yeah", "okay", "ok", "wait", "now", "never", "again", "more",
    ]
    static let cyrillicDoubles: Set<String> = [
        "да", "нет", "очень", "чуть", "еле", "вот", "так", "ну", "ай", "ха", "ой", "ух", "ох", "фу", "ага", "ого",
        "бай", "тук", "тик", "ля",
    ]
    static let finnishDoubles: Set<String> = ["no", "niin", "joo", "ei", "tosi", "ihan", "ha", "juu", "kyllä"]
    static let germanDoubles: Set<String> = ["ja", "nein", "sehr", "so", "ha", "na", "da"]

    /// The protected doubles for the languages the take may be in. The Latin list is the default
    /// for every language and always included: takes in any language can carry English words,
    /// and its words are Latin letters, so they cannot collide with Cyrillic or Greek text.
    /// Cyrillic languages add the Cyrillic list, Finnish and German add their own.
    static func protectedDoubles(for languages: [DictationLanguage]) -> Set<String> {
        var words = latinDoubles
        for language in languages {
            if language.script == .cyrillic { words.formUnion(cyrillicDoubles) }
            if language == .finnish { words.formUnion(finnishDoubles) }
            if language == .german { words.formUnion(germanDoubles) }
        }
        return words
    }

    /// Collapses repeats in `text`. `languages` are the languages the take may be in (see
    /// `Fillers.candidates`); they only choose which doubles are kept. `written` are the
    /// dictionary spellings: a repeat inside one of them ("Duran Duran") is the name, not a stutter.
    public static func remove(from text: String, languages: [DictationLanguage], written: [String] = []) -> String {
        let protected = protectedDoubles(for: languages)
        let names = written.map { " " + $0.lowercased() + " " }
        // Quoted runs are left out, so a repeat never reaches into or across a quotation.
        return TextTidy.outsideQuotedRuns(text) { collapse($0, protected: protected, names: names) }
    }

    /// Longest phrases first (three words, then two, then one), repeated until nothing changes,
    /// so "I I I think" and nested repeats end as one copy. `names` are the dictionary spellings
    /// in lower case with a space on each side.
    static func collapse(_ text: String, protected: Set<String>, names: [String]) -> String {
        var current = text
        while true {
            var next = current
            for length in [3, 2, 1] {
                // The phrase, then one or more copies of it, each copy a whole word at its end.
                let phrase = word + String(repeating: "[ \\t]+" + word, count: length - 1)
                let pattern = before + "(" + phrase + ")(?:" + gap + "\\1" + after + ")+"
                let regex = RegexCache.regex(pattern, caseInsensitive: true)
                let source = next as NSString
                var out = ""
                var cursor = 0
                for match in regex.matches(in: next, range: NSRange(location: 0, length: source.length)) {
                    let first = source.substring(with: match.range(at: 1))
                    let whole = source.substring(with: match.range)
                    out += source.substring(with: NSRange(location: cursor, length: match.range.location - cursor))
                    out += isIntended(whole, first: first, length: length, protected: protected, names: names) ? whole : first
                    cursor = match.range.location + match.range.length
                }
                out += source.substring(from: cursor)
                next = out
            }
            if next == current { return current }
            current = next
        }
    }

    /// Whether a found repeat (`whole`, made of copies of `first`, `length` words each) was meant:
    /// - every word of it is a protected double ("no no", "ha ha ha ha", "had had")
    /// - one word, every copy capitalised and longer than one letter: a name ("Bora Bora"),
    ///   while "I I" and "The the" are stutters. A word with an apostrophe is no name here:
    ///   "I'm" is always capitalised, so "I'm I'm" is a stutter
    /// - it is part of a dictionary spelling ("Duran Duran")
    static func isIntended(_ whole: String, first: String, length: Int, protected: Set<String>, names: [String]) -> Bool {
        let words = whole.split(whereSeparator: { $0 == " " || $0 == "\t" || $0 == "," }).map(String.init)
        if first.split(whereSeparator: { $0 == " " || $0 == "\t" }).allSatisfy({ protected.contains($0.lowercased()) }) { return true }
        let hasApostrophe = first.contains("'") || first.contains("\u{2019}")
        if length == 1, first.count > 1, !hasApostrophe, words.allSatisfy({ $0.first?.isUppercase == true }) { return true }
        let spoken = " " + words.joined(separator: " ").lowercased() + " "
        return names.contains { $0.contains(spoken) }
    }
}
