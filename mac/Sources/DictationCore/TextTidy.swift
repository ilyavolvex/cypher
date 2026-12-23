import Foundation

/// A deterministic, word-preserving tidy pass over the engine's text. It touches spacing,
/// broken punctuation, the standalone English "i" and the case of the first letter of a
/// sentence; it never adds, removes or reorders words. Line breaks (from a spoken "new line")
/// are kept.
public enum TextTidy {
    /// The final pass: spacing and punctuation, then "i" and sentence capitals.
    /// `languages` are the languages the take may be in; `keepCapitals` are dictionary spellings
    /// whose first letter must stay as written (for example "ffmpeg") even at a sentence start.
    public static func apply(_ text: String, languages: [DictationLanguage] = [], keepCapitals: Set<String> = []) -> String {
        var out = normalizeSpacingAndPunctuation(text)
        // Spaces at the ends go; a line break at either end was asked for and stays.
        out = replace(out, "^ +| +$", "")
        if capitalizesI(languages) { out = capitalizeI(out) }
        return capitalizeSentences(out, keepCapitals: keepCapitals)
    }

    /// Spacing and punctuation only, with line breaks kept: runs of spaces and tabs become one
    /// space, spaces around a line break go, three or more line breaks become two, no space
    /// before closing marks or after opening brackets, doubled marks are reduced, and a letter
    /// glued to a ",", "?", "!" or ";" gets its space. Digits, decimals, URLs and paths are not
    /// touched ("3,500", "v1.2", "github.com", "a/b").
    public static func normalizeSpacingAndPunctuation(_ text: String) -> String {
        var s = replace(text, "[^\\S\\n]+", " ")         // any horizontal whitespace run -> one space
        s = replace(s, " *\\n *", "\n")                  // " \n " -> "\n"
        s = replace(s, "\\n{3,}", "\n\n")
        // "yes , really ." -> "yes, really.". Only a run of marks that ends the word: "cd ../src"
        // and ".5" are not punctuation.
        s = replace(s, " +([,.;:!?)\\]}]+)(?=\\s|$|[\"\u{201D}\u{00BB}'\u{2019}])", "$1")
        s = replace(s, "([(\\[{\u{201C}]) +", "$1")      // "( hello" -> "(hello"
        // Doubled marks. An ellipsis "..." and "?!" / "!?" are left alone; two dots only count
        // at the end of a word, so "../src" keeps its path.
        s = replace(s, ",{2,}", ",")
        s = replace(s, ",\\.", ".")
        s = dropCommaAfterDot(s)
        s = replace(s, "(?<!\\.)\\.\\.(?!\\S)", ".")
        return spaceAfterMarks(s)
    }

    /// ".," -> ".", unless the dot ends an abbreviation: a dotted form ("a.m.,", "U.S.,", "e.g.,",
    /// "т.д.,") or a word of `abbreviations` ("etc.,"), or is part of an ellipsis ("...,").
    static func dropCommaAfterDot(_ text: String) -> String {
        guard text.contains(".,") else { return text }
        let source = text as NSString
        var out = ""
        var cursor = 0
        for match in RegexCache.regex("([^\\s,]*)\\.,").matches(in: text, range: NSRange(location: 0, length: source.length)) {
            let word = source.substring(with: match.range(at: 1))
            out += source.substring(with: NSRange(location: cursor, length: match.range.location - cursor))
            let keep = word.contains(".") || abbreviations.contains(word.lowercased())
            out += keep ? source.substring(with: match.range) : word + "."
            cursor = match.range.location + match.range.length
        }
        return out + source.substring(from: cursor)
    }

    /// `transform` applied to the text outside quoted runs ("...", curly quotes, guillemets);
    /// the quoted runs stay exactly as they are.
    static func outsideQuotedRuns(_ text: String, _ transform: (String) -> String) -> String {
        let source = text as NSString
        var out = ""
        var cursor = 0
        for match in RegexCache.regex(quotedRun).matches(in: text, range: NSRange(location: 0, length: source.length)) {
            out += transform(source.substring(with: NSRange(location: cursor, length: match.range.location - cursor)))
            out += source.substring(with: match.range)
            cursor = match.range.location + match.range.length
        }
        return out + transform(source.substring(from: cursor))
    }

    /// A quoted run: straight quotes, curly quotes, guillemets.
    static let quotedRun = "\"[^\"]*\"|\u{201C}[^\u{201D}]*\u{201D}|\u{00AB}[^\u{00BB}]*\u{00BB}"

    /// "Hello,world" -> "Hello, world", "Really?Yes" -> "Really? Yes". Word by word, skipping any
    /// word that looks like a URL, path, address or identifier, where these marks are syntax.
    static func spaceAfterMarks(_ text: String) -> String {
        guard RegexCache.contains(text, "[,?!;]\\p{L}") else { return text }
        return text.components(separatedBy: " ").map { token in
            if RegexCache.contains(token, "[/\\\\@=&_]") { return token }
            return replace(token, "([,?!;])(?=\\p{L})", "$1 ")
        }.joined(separator: " ")
    }

    /// Languages in which a standalone "i" is a word of its own ("and" in Polish, Czech, Slovak,
    /// Croatian and Slovenian, "in" in Swedish and Danish, "the" in Italian). With any of them a
    /// candidate, "i" is left as it is.
    static let languagesWithWordI: Set<DictationLanguage> = [.polish, .czech, .slovak, .croatian, .slovenian, .swedish, .danish, .italian]

    static func capitalizesI(_ languages: [DictationLanguage]) -> Bool {
        languages.contains(.english) && !languages.contains(where: languagesWithWordI.contains)
    }

    /// The English pronoun written in lower case, alone or as "i'm", "i've", "i'll", "i'd". Not
    /// part of a longer word, a path, a URL or an identifier ("x.i", "i.e.", "pi"), and not
    /// directly inside quotes.
    static let lowerI = "(?<![\\p{L}\\p{N}_./\\\\@'\u{2019}\"\u{201C}\u{00AB}-])i(?=(?:['\u{2019}](?:m|ve|ll|d))?(?![\\p{L}\\p{N}_/\\\\@'\u{2019}\"\u{201D}\u{00BB}-])(?!\\.[\\p{L}\\p{N}]))"

    static func capitalizeI(_ text: String) -> String {
        // Case-sensitive on purpose: only the lower-case "i" is a candidate.
        outsideQuotedRuns(text) { RegexCache.replace($0, lowerI, "I") }
    }

    /// Upper-cases the first letter of the text and the first letter after ". ", "? ", "! " or a
    /// line break. Letters already upper case, and text after other marks (for example "e.g.
    /// this"), are only changed in the sentence-start positions named here. A word with a capital
    /// inside ("macOS", "iPhone", "eBay") or a dictionary spelling in `keepCapitals` keeps its
    /// first letter as written.
    static func capitalizeSentences(_ text: String, keepCapitals: Set<String> = []) -> String {
        let chars = Array(text)
        var result = ""
        var atSentenceStart = true
        var previous: Character?
        for (index, ch) in chars.enumerated() {
            if atSentenceStart, ch.isLetter {
                result += keepsFirstLetter(chars, from: index, keepCapitals: keepCapitals) ? String(ch) : ch.uppercased()
                atSentenceStart = false
            } else {
                result.append(ch)
                if ch.isLetter || ch.isNumber { atSentenceStart = false }
            }
            if ch == "\n" {
                atSentenceStart = true
            } else if ch == " ", let p = previous,
                      "?!".contains(p) || (p == "." && !endsWithAbbreviation(result, next: index + 1 < chars.count ? chars[index + 1] : nil)) {
                atSentenceStart = true
            }
            previous = ch
        }
        return result
    }

    /// Whether the word starting at `index` must keep its first letter: it has an upper-case
    /// letter after the first, or it is (or starts) a dictionary spelling.
    private static func keepsFirstLetter(_ chars: [Character], from index: Int, keepCapitals: Set<String>) -> Bool {
        var end = index
        while end < chars.count, chars[end].isLetter || chars[end].isNumber || chars[end] == "'" || chars[end] == "\u{2019}" { end += 1 }
        let word = String(chars[index..<end])
        if word.dropFirst().contains(where: \.isUppercase) { return true }
        return keepCapitals.contains { $0 == word || $0.hasPrefix(word + " ") }
    }

    /// Words before a ". " that are abbreviations, after which the next word does not start a
    /// new sentence. Compared in lower case.
    static let abbreviations: Set<String> = [
        "e.g", "i.e", "etc", "vs", "mr", "mrs", "ms", "dr", "st",
        "fig", "inc", "ltd", "prof", "jr", "sr", "no", "vol", "approx",
        "т.д", "т.п", "т.е", "др", "г", "ул",
    ]

    /// Abbreviations that are also ordinary words ("The answer is no."): they only count before a
    /// number ("see no. 5", "vol. 2", "fig. 3").
    static let numberAbbreviations: Set<String> = ["no", "vol", "fig"]

    /// True when the text before the trailing ". " is a short abbreviation like "e.g." or "Mr.".
    /// `next` is the character after the space.
    private static func endsWithAbbreviation(_ text: String, next: Character?) -> Bool {
        let body = text.dropLast(2) // remove ". "
        let lastWord = (body.split(whereSeparator: { $0 == " " || $0 == "\n" }).last.map(String.init) ?? "").lowercased()
        guard abbreviations.contains(lastWord) else { return false }
        return !numberAbbreviations.contains(lastWord) || next?.isNumber == true
    }

    private static func replace(_ s: String, _ pattern: String, _ template: String) -> String {
        RegexCache.replace(s, pattern, template)
    }
}
