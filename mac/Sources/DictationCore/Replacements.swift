import Foundation

/// One dictionary word: how it should be written, and optionally how the engine tends to hear it.
public struct DictionaryEntry: Codable, Identifiable, Hashable, Sendable {
    public var id: UUID
    /// The spelling that ends up in the text.
    public var written: String
    /// What the engine produces instead. Empty means "only fix the spelling of `written` itself".
    public var heard: String

    public init(id: UUID = UUID(), written: String, heard: String = "") {
        self.id = id
        self.written = written
        self.heard = heard
    }
}

/// Applies dictionary entries to a finished transcript.
public enum Replacements {
    /// Replaces every whole-word, case-insensitive match of an entry's heard phrase (and of its
    /// written form, so casing gets normalised) with the written form. Longer phrases go first so
    /// "Maria Lindqvist" is not split by a shorter "Maria" entry.
    public static func apply(to text: String, entries: [DictionaryEntry]) -> String {
        var rules: [(pattern: String, written: String)] = []
        for entry in entries {
            let written = entry.written.trimmingCharacters(in: .whitespacesAndNewlines)
            guard !written.isEmpty else { continue }
            for phrase in [entry.heard, written] {
                let words = phrase.split(whereSeparator: \.isWhitespace).map(String.init)
                guard !words.isEmpty else { continue }
                rules.append((words.map(NSRegularExpression.escapedPattern(for:)).joined(separator: "\\s+"), written))
            }
        }
        guard !rules.isEmpty else { return text }
        // Longest pattern first: the alternation tries them in order, so a longer phrase wins
        // over a shorter one starting at the same place. One pass means a replacement is never
        // rewritten again by another rule.
        rules.sort { $0.pattern.count > $1.pattern.count }
        let alternatives = rules.map { "(" + $0.pattern + ")" }.joined(separator: "|")
        // Letters and digits on either side mean we are inside another word.
        let pattern = "(?<![\\p{L}\\p{N}])(?:" + alternatives + ")(?![\\p{L}\\p{N}])"
        guard let regex = try? NSRegularExpression(pattern: pattern, options: [.caseInsensitive]) else { return text }

        let source = text as NSString
        var result = ""
        var cursor = 0
        for match in regex.matches(in: text, range: NSRange(location: 0, length: source.length)) {
            guard let group = (1...rules.count).first(where: { match.range(at: $0).location != NSNotFound }) else { continue }
            result += source.substring(with: NSRange(location: cursor, length: match.range.location - cursor))
            result += rules[group - 1].written
            cursor = match.range.location + match.range.length
        }
        result += source.substring(from: cursor)
        return result
    }
}
