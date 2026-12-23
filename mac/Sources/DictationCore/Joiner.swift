import Foundation
import NaturalLanguage

/// Decides how a dictation joins the text around the cursor: whether it needs a leading space,
/// whether its first word should lose the capital because it continues a sentence, and whether
/// it ends with a space so the user can go on typing by hand.
///
/// The trailing space is the normal case: every dictation ends with exactly one, unless it ends
/// with a line break, or the character right after the cursor is already a space or closing
/// punctuation (when that can be read). Because our own pastes end with a space, the leading
/// space is mostly a backup, for text the user typed by hand or an older paste.
///
/// The preferred source is the text right before the cursor, read through Accessibility. Apps
/// that do not expose it (many web and Electron apps, terminals) fall back to what this app
/// pasted last: same app, a few minutes ago, nothing since that suggests the cursor moved.
/// No word is changed except the case of the first letter.
public enum Joiner {
    /// What is known about the insertion point.
    public enum Context: Equatable, Sendable {
        /// Text before the cursor (or before the selection being replaced). Empty at the start of
        /// the field. Only the end matters, so a short tail is enough.
        case known(before: String)
        case unknown
    }

    /// What comes right after the cursor (or after the selection being replaced).
    public enum Following: Equatable, Sendable {
        /// Could not be read: the trailing space is added.
        case unknown
        /// The cursor is at the end of the field.
        case end
        case character(Character)
    }

    /// Our own last paste, for the fallback. `text` is exactly what was pasted, trailing space included.
    public struct LastPaste: Equatable, Sendable {
        public var app: String
        public var time: Double
        public var text: String
        public init(app: String, time: Double, text: String) {
            self.app = app
            self.time = time
            self.text = text
        }
    }

    /// What the user did in between, seen from outside the target app.
    public enum Activity: Equatable, Sendable {
        case none
        /// Typed something; the last key was Return (so the cursor is at a line start).
        case typedReturn
        /// Typed, clicked or switched apps: the cursor may be anywhere now.
        case other
    }

    public struct Decision: Equatable, Sendable {
        public var space: Bool
        public var lowercaseFirst: Bool
        /// One space after the dictation.
        public var trailingSpace: Bool
        /// A few words for the timing log.
        public var reason: String
        public init(space: Bool, lowercaseFirst: Bool, trailingSpace: Bool = false, reason: String) {
            self.space = space
            self.lowercaseFirst = lowercaseFirst
            self.trailingSpace = trailingSpace
            self.reason = reason
        }
    }

    /// The fallback trusts our last paste for this long.
    public static let window: Double = 180

    /// How the text before the insertion point ends.
    enum Ending: Equatable {
        case empty, lineBreak, opener
        case whitespace(after: Before)
        case sentenceEnd, midSentence

        /// What comes before trailing spaces, for the capital only.
        enum Before: Equatable { case start, sentenceEnd, midSentence }
    }

    public static func decide(context: Context, following: Following = .unknown, app: String, now: Double, last: LastPaste?,
                              activity: Activity, text: String, keepCapitals: Set<String> = []) -> Decision {
        var decision = leading(context: context, app: app, now: now, last: last, activity: activity, text: text, keepCapitals: keepCapitals)
        decision.trailingSpace = needsTrailingSpace(text, following: following)
        return decision
    }

    /// One space after the dictation, so typing can go on by hand. Not after a line break (the
    /// next line starts clean), and not when what follows the cursor is known to be a space or
    /// punctuation that closes, which already separates or must stay attached.
    static func needsTrailingSpace(_ text: String, following: Following) -> Bool {
        guard let last = text.last, !last.isWhitespace else { return false }
        if case .character(let next) = following, next.isWhitespace || attachingPunctuation.contains(next) { return false }
        return true
    }

    /// The leading space and the capital.
    private static func leading(context: Context, app: String, now: Double, last: LastPaste?, activity: Activity,
                                text: String, keepCapitals: Set<String>) -> Decision {
        // Text that starts with closing punctuation attaches to what is before it.
        if let first = text.first, attachingPunctuation.contains(first) {
            return Decision(space: false, lowercaseFirst: false, reason: "text starts with punctuation")
        }
        // A spoken "new line" or "new paragraph" at the start: the break itself separates, a
        // space before it would be left dangling at the end of the line above.
        if let first = text.first, first.isNewline {
            return Decision(space: false, lowercaseFirst: false, reason: "text starts with a line break")
        }
        let canLower = firstWordCanBeLowercased(text, keepCapitals: keepCapitals)
        switch context {
        case .known(let before):
            switch ending(of: before) {
            case .empty: return Decision(space: false, lowercaseFirst: false, reason: "field start")
            case .lineBreak: return Decision(space: false, lowercaseFirst: false, reason: "line start")
            case .opener: return Decision(space: false, lowercaseFirst: false, reason: "after opening bracket or quote")
            case .whitespace(let after):
                let lower = after == .midSentence && canLower
                return Decision(space: false, lowercaseFirst: lower, reason: "after a space" + (lower ? ", mid sentence" : ""))
            case .sentenceEnd: return Decision(space: true, lowercaseFirst: false, reason: "space after sentence end")
            case .midSentence:
                return Decision(space: true, lowercaseFirst: canLower, reason: "space mid sentence")
            }
        case .unknown:
            guard let last else { return Decision(space: false, lowercaseFirst: false, reason: "no context, no earlier paste") }
            guard last.app == app else { return Decision(space: false, lowercaseFirst: false, reason: "no context, other app") }
            guard now - last.time <= window else { return Decision(space: false, lowercaseFirst: false, reason: "no context, last paste too old") }
            let end = ending(of: last.text)
            switch activity {
            case .typedReturn:
                return Decision(space: false, lowercaseFirst: false, reason: "fallback, Return typed since")
            case .other:
                // Unsure where the cursor is: a stray space after a finished sentence is the lesser harm.
                let space = end == .sentenceEnd
                return Decision(space: space, lowercaseFirst: false, reason: "fallback, activity since" + (space ? ", space after sentence end" : ""))
            case .none:
                switch end {
                case .sentenceEnd: return Decision(space: true, lowercaseFirst: false, reason: "fallback, space after sentence end")
                case .midSentence: return Decision(space: true, lowercaseFirst: canLower, reason: "fallback, space mid sentence")
                // Our last paste ended with its trailing space: no second one, and the capital is
                // decided by the text before that space.
                case .whitespace(let after):
                    let lower = after == .midSentence && canLower
                    return Decision(space: false, lowercaseFirst: lower, reason: "fallback, after our trailing space" + (lower ? ", mid sentence" : ""))
                default: return Decision(space: false, lowercaseFirst: false, reason: "fallback, last paste ended open")
                }
            }
        }
    }

    /// The dictation as it is pasted: leading space, first letter, trailing space.
    public static func apply(_ decision: Decision, to text: String) -> String {
        applyWithoutTrailingSpace(decision, to: text) + (decision.trailingSpace ? " " : "")
    }

    /// The same without the trailing space: what History keeps and what goes on the clipboard
    /// when the paste is impossible.
    public static func applyWithoutTrailingSpace(_ decision: Decision, to text: String) -> String {
        var out = text
        if decision.lowercaseFirst, let first = out.first {
            out = first.lowercased() + out.dropFirst()
        }
        return decision.space ? " " + out : out
    }

    // MARK: Character classes

    static let openers: Set<Character> = ["(", "[", "{", "“", "‘", "«", "„", "‚", "¿", "¡"]
    /// Closing quotes and brackets. Shared with `SentenceEnd`, which looks behind them too.
    static let closers: Set<Character> = [")", "]", "}", "”", "’", "»", "\"", "'"]
    /// Punctuation that belongs to the word before it: no space goes in front of it.
    static let attachingPunctuation: Set<Character> = [",", ".", ";", ":", "!", "?", ")", "]", "}", "”", "’", "»", "…"]
    static let sentenceEnders: Set<Character> = [".", "!", "?", "…"]

    static func ending(of text: String) -> Ending {
        guard let last = text.last else { return .empty }
        if last.isNewline { return .lineBreak }
        if last.isWhitespace {
            var rest = Substring(text)
            while let c = rest.last, c.isWhitespace, !c.isNewline { rest = rest.dropLast() }
            switch ending(of: String(rest)) {
            case .empty, .lineBreak, .opener: return .whitespace(after: .start)
            case .sentenceEnd: return .whitespace(after: .sentenceEnd)
            default: return .whitespace(after: .midSentence)
            }
        }
        if openers.contains(last) { return .opener }
        // A straight quote opens when it follows a space or starts the text.
        if last == "\"" || last == "'" {
            let before = text.dropLast().last
            if before == nil || before!.isWhitespace || openers.contains(before!) { return .opener }
        }
        // "He left." and "(He left.)" both end a sentence.
        let core = text.reversed().drop { closers.contains($0) }
        if let mark = core.first, sentenceEnders.contains(mark) { return .sentenceEnd }
        return .midSentence
    }

    /// The capital stays on "I", on names, on words written with inner capitals (AI, iPhone) and
    /// on the user's dictionary words; any other first word may continue a sentence in lower case.
    static func firstWordCanBeLowercased(_ text: String, keepCapitals: Set<String>) -> Bool {
        let word = String(text.prefix { $0.isLetter || $0.isNumber || $0 == "'" || $0 == "’" })
        guard let first = word.first, first.isUppercase else { return false }
        let base = word.split(whereSeparator: { $0 == "'" || $0 == "’" }).first.map(String.init) ?? word
        if base == "I" { return false }
        if word.dropFirst().contains(where: \.isUppercase) { return false }
        if keepCapitals.contains(base) || keepCapitals.contains(word) { return false }
        // A dictionary entry of several words ("Claude Code") keeps the capital of its first word.
        if keepCapitals.contains(where: { $0.hasPrefix(word + " ") }) { return false }
        let tagger = NLTagger(tagSchemes: [.nameType])
        tagger.string = text
        let (tag, _) = tagger.tag(at: text.startIndex, unit: .word, scheme: .nameType)
        if let tag, [.personalName, .placeName, .organizationName].contains(tag) { return false }
        return true
    }
}
