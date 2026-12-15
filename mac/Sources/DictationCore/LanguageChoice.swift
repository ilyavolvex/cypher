import Foundation

/// Decides which of the user's languages a dictation was spoken in.
///
/// The engine decodes the same audio once per alphabet (for English and Russian: once held to
/// Latin letters, once to Cyrillic). Held to the wrong alphabet, the model has to pick tokens it
/// does not believe in, so its token probabilities drop, and the text stops being real words.
/// Each candidate's score is
///
///     mean log token probability + share of real words + head start for Latin
///
/// and the highest score wins. The Latin head start was measured on the spoken corpus in the
/// engine tests: accented English decoded in Cyrillic reads like Russian to the model (it simply
/// transliterates), while Russian decoded in Latin breaks down much harder, so without the head
/// start accented English would lose. With it, every corpus take of 4 or more words was right.
public enum LanguageChoice {
    /// Measured on the corpus (see the engine's language tests): English and Russian takes are
    /// separated around this value, with the gap from 0.6 to 1.3 on long takes.
    public static let latinHeadStart = 0.9
    /// Short takes whose scores are closer than this are a coin toss and go to the tie break.
    public static let tieMargin = 0.3
    /// Takes up to this many words count as short.
    public static let shortTake = 3
    /// The previous dictation's language is followed in a tie if it was this recent.
    public static let previousWindow: TimeInterval = 5 * 60

    /// The evidence from one decode.
    public struct Candidate: Sendable, Equatable {
        /// The selected language this decode stands for (one per alphabet).
        public let language: DictationLanguage
        /// Mean natural log of the token probabilities; 0 is a fully confident decode.
        public let meanLogConfidence: Double
        /// Share of words the language's spelling dictionary knows, nil without a dictionary.
        public let realWordShare: Double?
        public let wordCount: Int

        public init(language: DictationLanguage, meanLogConfidence: Double, realWordShare: Double?, wordCount: Int) {
            self.language = language
            self.meanLogConfidence = meanLogConfidence
            self.realWordShare = realWordShare
            self.wordCount = wordCount
        }
    }

    public enum Reason: String, Sendable { case score, previous, firstSelected = "first selected" }

    public struct Score: Sendable, Equatable {
        public let language: DictationLanguage
        public let total: Double
        public let confidence: Double
        /// Nil when real words were left out (a dictionary was missing).
        public let realWords: Double?
    }

    public struct Decision: Sendable, Equatable {
        public let language: DictationLanguage
        public let reason: Reason
        public let scores: [Score]
    }

    /// Picks the spoken language. `selection` is the user's languages (for the first-selected
    /// fallback); `previous` is the last dictation's language and when it was made.
    public static func choose(_ candidates: [Candidate], selection: [DictationLanguage],
                              previous: (language: DictationLanguage, at: Date)?, now: Date) -> Decision {
        // Real words only count when every candidate has a dictionary; otherwise the one with a
        // dictionary would get a bonus the other cannot earn.
        let useWords = candidates.allSatisfy { $0.realWordShare != nil }
        let scores = candidates.map { c in
            let words = useWords ? c.realWordShare : nil
            let total = c.meanLogConfidence + (words ?? 0) + (c.language.script == .latin ? latinHeadStart : 0)
            return Score(language: c.language, total: total, confidence: c.meanLogConfidence, realWords: words)
        }
        let first = LanguageSelection.ordered(selection).first ?? candidates.first?.language ?? .english
        guard candidates.count > 1 else {
            return Decision(language: candidates.first?.language ?? first, reason: .score, scores: scores)
        }
        let words = candidates.map(\.wordCount).max() ?? 0
        // Nothing heard in any alphabet: nothing to compare.
        guard words > 0 else { return Decision(language: first, reason: .firstSelected, scores: scores) }

        let ranked = scores.sorted { $0.total > $1.total }
        if words <= shortTake, ranked[0].total - ranked[1].total < tieMargin {
            let close = ranked.filter { ranked[0].total - $0.total < tieMargin }.map(\.language)
            if let previous, now.timeIntervalSince(previous.at) <= previousWindow,
               let match = close.first(where: { $0.script == previous.language.script }) {
                return Decision(language: match, reason: .previous, scores: scores)
            }
            let fallback = close.first(where: { $0.script == first.script }) ?? ranked[0].language
            return Decision(language: fallback, reason: .firstSelected, scores: scores)
        }
        return Decision(language: ranked[0].language, reason: .score, scores: scores)
    }

    /// The text to paste for the winner. For a non-Latin winner the unhinted decode is better when it
    /// is mostly in the winner's alphabet: the model then leaves English terms such as "iPhone" or
    /// "FBS" in Latin letters, which the hinted decode would spell out in Cyrillic ("айфон").
    /// When it is mostly Latin it drifted, and the hinted decode is used.
    public static func outputText(winner: DictationLanguage, hinted: String, unhinted: String?) -> String {
        guard winner.script != .latin, let unhinted else { return hinted }
        let all = words(in: unhinted)
        let latin = all.filter { DictationLanguage.Script.latin.allows($0) }.count
        let own = all.filter { winner.script.allows($0) }.count
        guard own > 0, latin + own == all.count, Double(latin) <= Double(all.count) / 3 else { return hinted }
        return unhinted
    }

    /// Letter runs in `text`; digits and punctuation are not words.
    public static func words(in text: String) -> [String] {
        text.components(separatedBy: CharacterSet.letters.inverted).filter { !$0.isEmpty }
    }

    /// Share of words `isWord` accepts, or nil for a text without words.
    public static func realWordShare(_ text: String, isWord: (String) -> Bool) -> Double? {
        let all = words(in: text)
        guard !all.isEmpty else { return nil }
        return Double(all.filter(isWord).count) / Double(all.count)
    }

    /// Mean natural log of the token probabilities. Probabilities are floored so a single zero
    /// cannot make the mean infinite; no tokens at all counts as a very poor decode.
    public static func meanLogConfidence(_ confidences: [Float]) -> Double {
        guard !confidences.isEmpty else { return -9 }
        return confidences.reduce(0) { $0 + log(max(Double($1), 1e-4)) } / Double(confidences.count)
    }
}

extension DictationLanguage.Script {
    /// Whether every character of `text` fits this alphabet the way the engine's hint judges it:
    /// digits, punctuation and currency signs fit every alphabet, ASCII letters only Latin. When the
    /// unhinted decode passes, the hinted decode would be identical and need not be run.
    public func allows(_ text: String) -> Bool {
        text.unicodeScalars.allSatisfy { s in
            let v = s.value
            if s.properties.generalCategory == .currencySymbol { return true }
            let asciiLetter = (0x41...0x5A).contains(v) || (0x61...0x7A).contains(v)
            if v < 0x80 { return self == .latin || !asciiLetter }
            switch self {
            case .latin:
                return (0xA0...0x24F).contains(v) || (0x300...0x36F).contains(v) || (0x1E00...0x1EFF).contains(v)
            case .cyrillic:
                return (0x400...0x4FF).contains(v)
            case .greek:
                return (0x370...0x3FF).contains(v) || (0x1F00...0x1FFF).contains(v)
            }
        }
    }
}
