import Foundation

/// A deterministic, word-preserving tidy pass over the engine's text. It only touches spacing and
/// the case of the first letter of a sentence; it never adds, removes or reorders words.
public enum TextTidy {
    public static func apply(_ text: String) -> String {
        var out = text.replacingOccurrences(of: "\\s+", with: " ", options: .regularExpression)
        // "word ," -> "word,"  (a stray space before closing punctuation)
        out = out.replacingOccurrences(of: " ([,.;:!?])", with: "$1", options: .regularExpression)
        out = out.trimmingCharacters(in: .whitespaces)
        return capitalizeSentences(out)
    }

    /// Upper-cases the first letter of the text and the first letter after ". ", "? " or "! ".
    /// Letters already upper case, and text after other marks (for example "e.g. this"), are only
    /// changed in the sentence-start positions named here.
    static func capitalizeSentences(_ text: String) -> String {
        var result = ""
        var atSentenceStart = true
        var previous: Character?
        for ch in text {
            if atSentenceStart, ch.isLetter {
                result += ch.uppercased()
                atSentenceStart = false
            } else {
                result.append(ch)
                if ch.isLetter || ch.isNumber { atSentenceStart = false }
            }
            if ch == " ", let p = previous, "?!".contains(p) || (p == "." && !endsWithAbbreviation(result)) {
                atSentenceStart = true
            }
            previous = ch
        }
        return result
    }

    /// True when the text before the trailing ". " is a short abbreviation like "e.g." or "Mr.",
    /// where the next word does not start a new sentence.
    private static func endsWithAbbreviation(_ text: String) -> Bool {
        let body = text.dropLast(2) // remove ". "
        let lastWord = body.split(separator: " ").last.map(String.init) ?? ""
        let lower = lastWord.lowercased()
        return ["e.g", "i.e", "etc", "vs", "mr", "mrs", "ms", "dr", "st"].contains(lower)
    }
}
