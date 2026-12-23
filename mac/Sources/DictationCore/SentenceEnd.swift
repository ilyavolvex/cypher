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

    /// `language` is the language the take was decided to be in. When it is nil, the last word is
    /// checked against the lists of `candidates` (the languages the take may be in), and only
    /// without candidates against every list: an English take must not lose its period because
    /// "door" or "over" leaves a sentence open in a language the user does not speak.
    ///
    /// A text ending in a line break (a spoken "new line" at the end) is left exactly as it is.
    /// With several lines only the last one is judged, so a short last line gets no period.
    public static func close(_ text: String, language: DictationLanguage? = nil, candidates: [DictationLanguage] = []) -> String {
        // Spaces and tabs at the ends go, line breaks are kept.
        let body = RegexCache.replace(text, "^[ \\t]+|[ \\t]+$", "")
        guard !body.hasSuffix("\n") else { return text }
        let line = body.split(separator: "\n", omittingEmptySubsequences: false).last.map(String.init) ?? body
        // The last character that is not a closing quote or bracket decides.
        guard let last = line.reversed().first(where: { !Joiner.closers.contains($0) }),
              last.isLetter || last.isNumber else { return text }
        guard wordCount(line) >= minimumWords else { return text }
        guard !endsOpen(line, language: language, candidates: candidates) else { return text }
        // Behind closing quotes and brackets: "(see the file)." and «так». keep the closer inside
        // the sentence, which is the rule in Russian and the common one for brackets in English.
        return body + "."
    }

    /// Whether the last word leaves the sentence open.
    static func endsOpen(_ text: String, language: DictationLanguage?, candidates: [DictationLanguage]) -> Bool {
        guard let run = text.split(whereSeparator: \.isWhitespace).last else { return false }
        let word = run.trimmingCharacters(in: .punctuationCharacters).lowercased()
        if let language { return openEndings[language]?.contains(word) ?? false }
        if !candidates.isEmpty { return candidates.contains { openEndings[$0]?.contains(word) ?? false } }
        return openEndings.values.contains { $0.contains(word) }
    }

    /// Words a statement does not end on, for the languages people most often dictate in here.
    /// (The brief listed Dutch "of" twice; it is in the set once.)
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
        .finnish: ["ja", "tai", "mutta", "että", "koska", "jos", "kun", "vaikka", "eli", "sekä", "vai", "kuin", "joka", "mikä"],
        .polish: ["i", "a", "ale", "lub", "albo", "że", "żeby", "bo", "ponieważ", "jeśli", "gdy", "nie", "w", "na", "z", "do",
                  "od", "dla", "po", "o", "za", "przed", "przez", "bez", "nad", "pod", "między"],
        .italian: ["il", "lo", "la", "i", "gli", "le", "un", "uno", "una", "e", "o", "ma", "che", "perché", "se", "di", "a",
                   "da", "in", "con", "su", "per", "tra", "fra", "del", "della", "dei", "delle", "al", "alla", "nel", "nella"],
        .portuguese: ["o", "a", "os", "as", "um", "uma", "uns", "umas", "e", "ou", "mas", "que", "porque", "se", "de", "do",
                      "da", "dos", "das", "em", "no", "na", "com", "para", "por", "meu", "minha", "seu", "sua", "nosso", "nossa"],
        .dutch: ["de", "het", "een", "en", "of", "maar", "want", "omdat", "dat", "als", "van", "in", "op", "met", "voor",
                 "naar", "bij", "uit", "over", "door", "onder", "tussen", "mijn", "jouw", "ons", "hun"],
        .swedish: ["en", "ett", "och", "eller", "men", "att", "för", "om", "när", "eftersom", "av", "i", "på", "med", "till",
                   "från", "hos", "under", "över", "mellan", "min", "mitt", "din", "ditt", "vår", "vårt"],
        .czech: ["a", "i", "ale", "nebo", "že", "aby", "protože", "když", "pokud", "jestli", "ne", "v", "ve", "na", "s", "se",
                 "z", "ze", "k", "ke", "do", "od", "pro", "po", "o", "za", "u", "při", "bez", "přes", "nad", "pod", "před", "mezi"],
    ]

    /// Whitespace-separated runs that hold at least one letter or digit ("I'll" is one word).
    static func wordCount(_ text: String) -> Int {
        text.split(whereSeparator: \.isWhitespace).filter { $0.contains { $0.isLetter || $0.isNumber } }.count
    }
}
