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
    /// <paramref name="language"/> is the language the take was decided to be in; null checks the
    /// last word against the lists of every language.
    /// </summary>
    public static string Close(string text, DictationLanguage? language = null)
    {
        // string.Trim removes exactly Foundation's whitespacesAndNewlines (Z*, U+0009 to U+000D, U+0085).
        var body = text.Trim();
        // The last character that is not a closing quote or bracket decides.
        var last = Enumerable.Reverse(SwiftText.Characters(body)).FirstOrDefault(c => !Joiner.Closers.Contains(c));
        if (last is null || !(SwiftText.IsLetter(last) || SwiftText.IsNumber(last))) return text;
        if (WordCount(body) < MinimumWords) return text;
        if (EndsOpen(body, language)) return text;
        // Behind closing quotes and brackets: "(see the file)." and \u00ABтак\u00BB. keep the closer inside
        // the sentence, which is the rule in Russian and the common one for brackets in English.
        return body + ".";
    }

    /// <summary>Whether the last word leaves the sentence open.</summary>
    internal static bool EndsOpen(string text, DictationLanguage? language)
    {
        var runs = SwiftText.Split(text, SwiftText.IsWhitespace);
        if (runs.Count == 0) return false;
        var word = SwiftText.Lowercased(TrimPunctuation(runs[^1]));
        if (language is { } l) return OpenEndings.TryGetValue(l, out var set) && set.Contains(word);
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
    };

    /// <summary>Whitespace-separated runs that hold at least one letter or digit ("I'll" is one word).</summary>
    internal static int WordCount(string text) =>
        SwiftText.Split(text, SwiftText.IsWhitespace)
            .Count(run => SwiftText.Characters(run).Any(c => SwiftText.IsLetter(c) || SwiftText.IsNumber(c)));
}
