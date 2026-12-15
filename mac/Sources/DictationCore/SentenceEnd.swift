import Foundation

/// Closes a finished dictation with a full stop when the engine left it open.
///
/// The speech model usually ends a statement with a mark, but not always: in real use a share
/// of dictations, mostly long ones, ended on a bare word. This is the last step of the text
/// path. It only ever appends one "." and never touches anything else.
///
/// A period is appended when the text ends on a letter or digit (any alphabet: Latin, Cyrillic,
/// Greek), possibly behind closing quotes or brackets, and it reads as a finished sentence:
/// - at least `minimumWords` words. A single word or a short fragment ("tomorrow", "Anna
///   Virtanen", "flights to Paris") is what people dictate into search boxes and form fields,
///   where a trailing "." is a typo to delete.
/// - the last word is not one a sentence cannot end on (`openEndings`: articles, conjunctions,
///   most prepositions, possessives). A take released mid-thought ("so what I wanted to say is
///   that") is continued by the next take, and a period there would make the next take start a
///   new sentence. Where a word is ambiguous ("that", "to") the list leans towards no period:
///   a missing final period is a smaller mistake than a full stop in the middle of a sentence.
/// Text ending on any other character (",", ":", ";", "-", "…", an emoji, an existing mark) is
/// left as it is: a comma or colon means the speaker is continuing, and the rest is not ours to judge.
public enum SentenceEnd {
    /// Dictations with fewer words than this stay without a period. An earlier sentence mark in a
    /// short dictation is deliberately no exception: "Dr. Smith" would look like two sentences.
    public static let minimumWords = 4

    /// `language` is the language the take was decided to be in; nil checks the last word
    /// against the lists of every language.
    public static func close(_ text: String, language: DictationLanguage? = nil) -> String {
        let body = text.trimmingCharacters(in: .whitespacesAndNewlines)
        // The last character that is not a closing quote or bracket decides.
        guard let last = body.reversed().first(where: { !Joiner.closers.contains($0) }),
              last.isLetter || last.isNumber else { return text }
        guard wordCount(body) >= minimumWords else { return text }
        guard !endsOpen(body, language: language) else { return text }
        // Behind closing quotes and brackets: "(see the file)." and «так». keep the closer inside
        // the sentence, which is the rule in Russian and the common one for brackets in English.
        return body + "."
    }

    /// Whether the last word leaves the sentence open.
    static func endsOpen(_ text: String, language: DictationLanguage?) -> Bool {
        guard let run = text.split(whereSeparator: \.isWhitespace).last else { return false }
        let word = run.trimmingCharacters(in: .punctuationCharacters).lowercased()
        if let language { return openEndings[language]?.contains(word) ?? false }
        return openEndings.values.contains { $0.contains(word) }
    }

    /// Words a statement does not end on, for the languages people most often dictate in here.
    /// Left out on purpose: words that also end sentences often enough, such as English "on",
    /// "in", "so", "then", German separable prefixes ("auf", "an", "mit") and Russian "как".
    static let openEndings: [DictationLanguage: Set<String>] = [
        .english: ["a", "an", "the", "and", "but", "or", "nor", "because", "if", "unless", "whether", "than", "that",
                   "which", "of", "to", "for", "with", "from", "into", "onto", "at", "about", "my", "your", "our",
                   "their", "its"],
        .russian: ["и", "а", "но", "или", "что", "чтобы", "если", "потому", "не", "в", "во", "на", "с", "со", "к", "ко",
                   "по", "для", "о", "об", "от", "до", "из", "за", "у", "при", "про", "без", "через", "над", "под",
                   "перед", "между"],
        .ukrainian: ["і", "й", "та", "а", "але", "або", "що", "щоб", "якщо", "бо", "не", "в", "у", "на", "з", "із", "зі",
                     "до", "від", "для", "по", "про", "за", "під", "над", "без", "через", "при"],
        .german: ["der", "die", "das", "den", "dem", "des", "ein", "eine", "einen", "einem", "einer", "eines", "und",
                  "oder", "aber", "weil", "dass", "wenn", "ob", "von", "für", "mein", "dein", "unser"],
        .french: ["le", "la", "les", "un", "une", "des", "du", "de", "et", "ou", "mais", "que", "parce", "si", "à", "au",
                  "aux", "avec", "pour", "dans", "sur", "mon", "ma", "mes", "ton", "ta", "tes", "son", "sa", "ses",
                  "notre", "votre"],
        .spanish: ["el", "la", "los", "las", "un", "una", "unos", "unas", "y", "e", "o", "u", "pero", "que", "porque",
                   "si", "de", "del", "a", "al", "con", "para", "por", "en", "mi", "tu", "su", "mis", "tus", "sus"],
    ]

    /// Whitespace-separated runs that hold at least one letter or digit ("I'll" is one word).
    static func wordCount(_ text: String) -> Int {
        text.split(whereSeparator: \.isWhitespace).filter { $0.contains { $0.isLetter || $0.isNumber } }.count
    }
}
