import Foundation

/// The text rules every dictation goes through, in one order shared by the pasted text and the
/// live preview. The full stop (SentenceEnd) and the join with the text around the cursor
/// (Joiner) come after this and only for the pasted text.
public enum TextPipeline {
    /// `languages` are the languages the take may be in (see `Fillers.candidates`).
    /// - `removeFillers`: hesitation sounds, and accidental repeats after the dictionary ran.
    /// - `removeVerbalFillers`: "you know", "I mean" and the like where commas set them apart.
    public static func apply(_ text: String, languages: [DictationLanguage], removeFillers: Bool,
                             removeVerbalFillers: Bool, entries: [DictionaryEntry]) -> String {
        var s = text
        if removeFillers { s = Fillers.remove(from: s, languages: languages) }
        if removeVerbalFillers { s = Fillers.removeVerbal(from: s, languages: languages) }
        s = SpokenFormatting.apply(s, languages: languages)
        s = TextTidy.normalizeSpacingAndPunctuation(s)
        s = Replacements.apply(to: s, entries: entries)
        // After the dictionary, so two mishearings of one word that became the same spelling
        // ("clot quote, clot cot" -> "Claude Code, Claude Code") collapse to one.
        let written = entries.map(\.written)
        if removeFillers { s = Stutters.remove(from: s, languages: languages, written: written) }
        return TextTidy.apply(s, languages: languages, keepCapitals: Set(written))
    }
}
