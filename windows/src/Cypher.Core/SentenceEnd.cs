using System.Globalization;
using System.Text;

namespace Cypher.Core;

/// <summary>
/// Closes a finished dictation with a full stop when the engine left it open.
///
/// The speech model usually ends a statement with a mark, but not always: in real use a share
/// of dictations, mostly long ones, ended on a bare word. This is the last step of the text
/// path. It only ever appends one "." and never touches anything else.
///
/// A period is appended when the text ends on a letter or digit (any alphabet: Latin, Cyrillic,
/// Greek), possibly behind closing quotes or brackets, and it reads as a finished sentence:
/// - at least <see cref="MinimumWords"/> words. A single word or a short fragment ("tomorrow",
///   "Anna Virtanen", "flights to Paris") is what people dictate into search boxes and form
///   fields, where a trailing "." is a typo to delete.
/// - the last word is not one a sentence cannot end on (<see cref="OpenEndings"/>: articles,
///   conjunctions, most prepositions, possessives). A take released mid-thought ("so what I
///   wanted to say is that") is continued by the next take, and a period there would make the
///   next take start a new sentence. Where a word is ambiguous ("that", "to") the list leans
///   towards no period: a missing final period is a smaller mistake than a full stop in the
///   middle of a sentence.
/// Text ending on any other character (",", ":", ";", "-", "\u2026", an emoji, an existing mark) is
/// left as it is: a comma or colon means the speaker is continuing, and the rest is not ours to judge.
/// </summary>
public static class SentenceEnd
{
    /// <summary>
    /// Dictations with fewer words than this stay without a period. An earlier sentence mark in a
    /// short dictation is deliberately no exception: "Dr. Smith" would look like two sentences.
    /// </summary>
    public const int MinimumWords = 4;

    /// <summary>
    /// <paramref name="language"/> is the language the take was decided to be in. When it is null,
    /// the last word is checked against the lists of <paramref name="candidates"/> (the languages
    /// the take may be in), and only without candidates against every list: an English take must
    /// not lose its period because "door" or "over" leaves a sentence open in a language the user
    /// does not speak.
    ///
    /// A text ending in a line break (a spoken "new line" at the end) is left exactly as it is.
    /// With several lines only the last one is judged, so a short last line gets no period.
    /// </summary>
    public static string Close(string text, DictationLanguage? language = null, IReadOnlyList<DictationLanguage>? candidates = null)
    {
        // Spaces and tabs at the ends go, line breaks are kept.
        var body = RegexCache.Replace(text, "^[ \\t]+|[ \\t]+$", "");
        var characters = SwiftText.Characters(body);
        if (characters.Count > 0 && characters[^1] == "\n") return text;
        // Swift's split(separator: "\n", omittingEmptySubsequences: false).last: the Characters after the last "\n".
        var line = string.Concat(characters.Skip(characters.LastIndexOf("\n") + 1));
        // The last character that is not a closing quote or bracket decides.
        var last = Enumerable.Reverse(SwiftText.Characters(line)).FirstOrDefault(c => !Joiner.Closers.Contains(c));
        if (last is null || !(SwiftText.IsLetter(last) || SwiftText.IsNumber(last))) return text;
        if (WordCount(line) < MinimumWords) return text;
        if (EndsOpen(line, language, candidates ?? [])) return text;
        // Behind closing quotes and brackets: "(see the file)." and \u00ABтак\u00BB. keep the closer inside
        // the sentence, which is the rule in Russian and the common one for brackets in English.
        return body + ".";
    }

    /// <summary>Whether the last word leaves the sentence open.</summary>
    internal static bool EndsOpen(string text, DictationLanguage? language, IReadOnlyList<DictationLanguage> candidates)
    {
        var runs = SwiftText.Split(text, SwiftText.IsWhitespace);
        if (runs.Count == 0) return false;
        var word = SwiftText.Lowercased(TrimPunctuation(runs[^1]));
        if (language is { } l) return OpenEndings.TryGetValue(l, out var set) && set.Contains(word);
        if (candidates.Count > 0) return candidates.Any(c => OpenEndings.TryGetValue(c, out var set) && set.Contains(word));
        return OpenEndings.Values.Any(set => set.Contains(word));
    }

    /// <summary>Foundation's <c>trimmingCharacters(in: .punctuationCharacters)</c>: category P, scalar by scalar.</summary>
    private static string TrimPunctuation(string text)
    {
        var runes = text.EnumerateRunes().ToList();
        static bool Punctuation(Rune r) => Rune.GetUnicodeCategory(r) is UnicodeCategory.ConnectorPunctuation
            or UnicodeCategory.DashPunctuation or UnicodeCategory.OpenPunctuation or UnicodeCategory.ClosePunctuation
            or UnicodeCategory.InitialQuotePunctuation or UnicodeCategory.FinalQuotePunctuation or UnicodeCategory.OtherPunctuation;
        int start = 0, end = runes.Count;
        while (start < end && Punctuation(runes[start])) start++;
        while (end > start && Punctuation(runes[end - 1])) end--;
        return string.Concat(runes.Skip(start).Take(end - start));
    }

    private static HashSet<string> Words(params string[] words) => new(words, SwiftText.CanonicalComparer);

    /// <summary>
    /// Words a statement does not end on, for the languages people most often dictate in here.
    /// (The brief listed Dutch "of" twice; it is in the set once.)
    /// Left out on purpose: words that also end sentences often enough, such as English "on",
    /// "in", "so", "then", German separable prefixes ("auf", "an", "mit") and Russian "как".
    /// </summary>
    internal static readonly Dictionary<DictationLanguage, HashSet<string>> OpenEndings = new()
    {
        [DictationLanguage.English] = Words("a", "an", "the", "and", "but", "or", "nor", "because", "if", "unless", "whether", "than", "that",
            "which", "of", "to", "for", "with", "from", "into", "onto", "at", "about", "my", "your", "our", "their", "its"),
        [DictationLanguage.Russian] = Words("и", "а", "но", "или", "что", "чтобы", "если", "потому", "не", "в", "во", "на", "с", "со", "к", "ко",
            "по", "для", "о", "об", "от", "до", "из", "за", "у", "при", "про", "без", "через", "над", "под", "перед", "между"),
        [DictationLanguage.Ukrainian] = Words("і", "й", "та", "а", "але", "або", "що", "щоб", "якщо", "бо", "не", "в", "у", "на", "з", "із", "зі",
            "до", "від", "для", "по", "про", "за", "під", "над", "без", "через", "при"),
        [DictationLanguage.German] = Words("der", "die", "das", "den", "dem", "des", "ein", "eine", "einen", "einem", "einer", "eines", "und",
            "oder", "aber", "weil", "dass", "wenn", "ob", "von", "für", "mein", "dein", "unser"),
        [DictationLanguage.French] = Words("le", "la", "les", "un", "une", "des", "du", "de", "et", "ou", "mais", "que", "parce", "si", "à", "au",
            "aux", "avec", "pour", "dans", "sur", "mon", "ma", "mes", "ton", "ta", "tes", "son", "sa", "ses", "notre", "votre"),
        [DictationLanguage.Spanish] = Words("el", "la", "los", "las", "un", "una", "unos", "unas", "y", "e", "o", "u", "pero", "que", "porque",
            "si", "de", "del", "a", "al", "con", "para", "por", "en", "mi", "tu", "su", "mis", "tus", "sus"),
        [DictationLanguage.Finnish] = Words("ja", "tai", "mutta", "että", "koska", "jos", "kun", "vaikka", "eli", "sekä", "vai", "kuin", "joka", "mikä"),
        [DictationLanguage.Polish] = Words("i", "a", "ale", "lub", "albo", "że", "żeby", "bo", "ponieważ", "jeśli", "gdy", "nie", "w", "na", "z", "do",
            "od", "dla", "po", "o", "za", "przed", "przez", "bez", "nad", "pod", "między"),
        [DictationLanguage.Italian] = Words("il", "lo", "la", "i", "gli", "le", "un", "uno", "una", "e", "o", "ma", "che", "perché", "se", "di", "a",
            "da", "in", "con", "su", "per", "tra", "fra", "del", "della", "dei", "delle", "al", "alla", "nel", "nella"),
        [DictationLanguage.Portuguese] = Words("o", "a", "os", "as", "um", "uma", "uns", "umas", "e", "ou", "mas", "que", "porque", "se", "de", "do",
            "da", "dos", "das", "em", "no", "na", "com", "para", "por", "meu", "minha", "seu", "sua", "nosso", "nossa"),
        [DictationLanguage.Dutch] = Words("de", "het", "een", "en", "of", "maar", "want", "omdat", "dat", "als", "van", "in", "op", "met", "voor",
            "naar", "bij", "uit", "over", "door", "onder", "tussen", "mijn", "jouw", "ons", "hun"),
        [DictationLanguage.Swedish] = Words("en", "ett", "och", "eller", "men", "att", "för", "om", "när", "eftersom", "av", "i", "på", "med", "till",
            "från", "hos", "under", "över", "mellan", "min", "mitt", "din", "ditt", "vår", "vårt"),
        [DictationLanguage.Czech] = Words("a", "i", "ale", "nebo", "že", "aby", "protože", "když", "pokud", "jestli", "ne", "v", "ve", "na", "s", "se",
            "z", "ze", "k", "ke", "do", "od", "pro", "po", "o", "za", "u", "při", "bez", "přes", "nad", "pod", "před", "mezi"),
    };

    /// <summary>Whitespace-separated runs that hold at least one letter or digit ("I'll" is one word).</summary>
    internal static int WordCount(string text) =>
        SwiftText.Split(text, SwiftText.IsWhitespace)
            .Count(run => SwiftText.Characters(run).Any(c => SwiftText.IsLetter(c) || SwiftText.IsNumber(c)));
}
