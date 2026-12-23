import Foundation

/// Turns the spoken commands "new line" and "new paragraph" (Russian "новая строка", "новый
/// абзац") into line breaks.
///
/// Only a command that stands on its own counts: it must follow the start of the text, a line
/// break or a mark (. ? ! , : ;) and be followed by the end, a line break or a mark. Words in
/// normal prose ("add a new line of code", "look at the new paragraph") never match. Nor does a
/// command right after a determiner or ordinal such as "the" or "next", even with a mark between.
///
/// The mark before the command stays ("Hello, new line, world" -> "Hello,\nworld"); marks and
/// spaces after it go, because the engine puts them there for the pause around the command.
/// Capitals after the break are TextTidy's job.
public enum SpokenFormatting {
    /// Words after which "new line" is part of the sentence, not a command.
    static let determiners = ["a", "an", "the", "this", "that", "my", "your", "our", "one", "each", "every", "next",
                              "first", "last", "second", "third"]

    /// The commands of one language and what they become. Paragraph first: one pass tries the
    /// alternatives in order.
    static func commands(_ language: DictationLanguage) -> [(phrase: String, output: String)] {
        switch language {
        case .english: [("new\\s+paragraph", "\n\n"), ("new\\s+line", "\n")]
        case .russian: [("новый\\s+абзац", "\n\n"), ("новая\\s+строка", "\n")]
        default: []
        }
    }

    /// `languages` are the languages the take may be in (see `Fillers.candidates`).
    public static func apply(_ text: String, languages: [DictationLanguage]) -> String {
        let rules = [DictationLanguage.english, .russian].filter(languages.contains).flatMap(commands)
        guard !rules.isEmpty else { return text }
        // A determiner right before the leading mark: "the, new line" is prose, not a command.
        let determinerEnd = "(?:^|[^\\p{L}])(?:" + determiners.joined(separator: "|") + ")$"
        var s = text
        for rule in rules where RegexCache.contains(s, rule.phrase, caseInsensitive: true) {
            let regex = RegexCache.regex("(^|\\n|[.?!,:;])[ \\t]*" + rule.phrase + "[ \\t]*(?:[.?!,:;]+[ \\t]*|(?=\\n)|$)",
                                         caseInsensitive: true)
            // One command's trailing mark is the next one's leading boundary, so a pass cannot see
            // two in a row: repeat until nothing changes.
            while true {
                let source = s as NSString
                var next = ""
                var cursor = 0
                for match in regex.matches(in: s, range: NSRange(location: 0, length: source.length)) {
                    let boundary = match.range(at: 1)
                    let before = source.substring(to: boundary.location)
                    next += source.substring(with: NSRange(location: cursor, length: match.range.location - cursor))
                    let isMark = boundary.length > 0 && source.substring(with: boundary) != "\n"
                    if isMark && RegexCache.contains(before, determinerEnd, caseInsensitive: true) {
                        next += source.substring(with: match.range)
                    } else {
                        next += source.substring(with: boundary) + rule.output
                    }
                    cursor = match.range.location + match.range.length
                }
                next += source.substring(from: cursor)
                if next == s { break }
                s = next
            }
        }
        return s
    }
}
