namespace Cypher.Core;

/// <summary>
/// Removes pure hesitation sounds ("uh", "um", "э-э", "öö") that stand alone as words, and tidies
/// the punctuation the removal leaves behind. Text without a filler comes back unchanged, code
/// unit for code unit.
///
/// What counts as a filler depends on the language: "um" is a hesitation in English but the
/// article in Portuguese and a preposition in German, "er" is a hesitation in English but "he" in
/// German and "there" in Dutch. Each language has its own list, and a sound that is a real word
/// in any language the take may be in is never removed.
/// </summary>
/// <remarks>
/// The patterns are the Mac app's ICU patterns. Where ICU and .NET match differently (case
/// folding, U+0345, letters outside the BMP) <see cref="IcuRegex"/> bridges the gap.
/// </remarks>
public static class Fillers
{
    // Regex fragments. Repeated letters cover stretched spellings ("ummm"). "err" (a real verb)
    // and a single "ö" are deliberately not matched.
    internal const string Uh = "u+h+", Um = "u+m+", Uhm = "u+h+m+", Er = "er", Erm = "e+r+m+";
    internal const string Hmm = "h+m+", Mm = "m{2,}", Mhm = "m+h+m+";
    internal const string FinnishOo = "ö{2,}";

    /// <summary>Hesitation spellings the engine writes in Latin text, whatever the language.</summary>
    internal static readonly string[] Latin = [Uh, Um, Uhm, Er, Erm, Hmm, Mm, Mhm];
    internal static readonly string[] Cyrillic = ["э+(?:-э+)*", "э+м+", "м{2,}", "м+-м+"];
    // A stretched or hyphenated Cyrillic "е". A single "е" and the word "ем" ("я ем", I eat) never
    // match: only these two spellings are used, and only for Ukrainian.
    internal const string CyrillicE = "е{2,}", CyrillicEHyphen = "е+(?:-е+)+";
    // Spanish and Italian "eh". Also a German word ("anyway"), see RealWords.
    internal const string Eh = "e+h+";

    /// <summary>The hesitation sounds of one language, before real words of other languages are taken out.</summary>
    internal static List<string> Own(DictationLanguage language)
    {
        // A Cyrillic take can keep English terms in Latin letters (see LanguageChoice.OutputText),
        // so Cyrillic languages also get the Latin list. None of its sounds is a Cyrillic word.
        List<string> list = language.Script() == Script.Cyrillic ? [.. Cyrillic, .. Latin] : [.. Latin];
        switch (language)
        {
            case DictationLanguage.Finnish: list.AddRange([FinnishOo, "ö+h+", "ö+m+"]); break;
            case DictationLanguage.German: list.AddRange(["ä+h+", "ä+h+m+", "ö+h+m+"]); break;
            case DictationLanguage.French: list.AddRange(["e+u+h+", "e+u+h+m+", "h+e+u+"]); break;
            case DictationLanguage.Spanish: list.Add(Eh); break;
            case DictationLanguage.Italian: list.AddRange(["e+h+m+", Eh]); break;
            case DictationLanguage.Polish: list.AddRange(["y{2,}", "e{2,}"]); break;
            case DictationLanguage.Ukrainian: list.AddRange([CyrillicEHyphen, CyrillicE]); break;
            // A single "ε" is left alone: it is also an interjection said on purpose.
            case DictationLanguage.Greek: list.AddRange(["ε{2,}", "ε+(?:-ε+)+", "ε+μ+", "μ{2,}"]); break;
        }
        return list;
    }

    /// <summary>Fillers that are real, common words in a language.</summary>
    internal static string[] RealWords(DictationLanguage language) => language switch
    {
        DictationLanguage.German => [Um, Er, Eh],                   // "um" around, at; "er" he; "eh" anyway
        DictationLanguage.Dutch => [Er],                            // there
        DictationLanguage.Danish or DictationLanguage.Swedish => [Er], // is, are / you, your
        DictationLanguage.Portuguese => [Um],                       // a, one
        DictationLanguage.Czech or DictationLanguage.Slovak or DictationLanguage.Slovenian or DictationLanguage.Croatian => [Um], // mind
        DictationLanguage.Estonian => [FinnishOo],                  // "öö" is night
        DictationLanguage.Russian => [CyrillicE],                   // "ее" is "её" (her) written without the dots
        _ => [],
    };

    /// <summary>
    /// The fillers removed when the take may be in any of <paramref name="languages"/>: every
    /// language's own sounds, minus those that are a real word in at least one of them. The order
    /// is kept, since the patterns are tried in it.
    /// </summary>
    internal static List<string> Removable(IReadOnlyList<DictationLanguage> languages)
    {
        var blocked = languages.SelectMany(RealWords).ToHashSet();
        var seen = new HashSet<string>();
        return languages.SelectMany(Own).Where(p => !blocked.Contains(p) && seen.Add(p)).ToList();
    }

    /// <summary>
    /// The languages a take may be in. The engine only tells alphabets apart, so every selected
    /// language of the decided alphabet stays a candidate; with one selected language of that
    /// alphabet the language is known. <paramref name="decided"/> is null when the selection has one alphabet.
    /// </summary>
    public static IReadOnlyList<DictationLanguage> Candidates(IReadOnlyList<DictationLanguage> selection, DictationLanguage? decided)
    {
        if (decided is not { } d) return selection;
        var same = selection.Where(l => l.Script() == d.Script()).ToList();
        return same.Count == 0 ? [d] : same;
    }

    /// <summary>
    /// "ah" is often an exclamation, so it only counts as a filler when it stands between commas
    /// or opens a sentence followed by a comma.
    /// </summary>
    private const string Ah = "a+h+";

    // Not inside a longer word, not hyphenated ("uh-oh"), not quoted ("hmmm" said on purpose).
    private static readonly string NothingBefore = "(?<!" + IcuRegex.LetterOrDigit("'\u2019\"\u201C\u00AB\u2018-") + ")";
    private static readonly string NothingAfter = "(?!" + IcuRegex.LetterOrDigit("'\u2019\"\u201D\u00BB-") + ")";

    private static string Word(string core) => NothingBefore + "(?:" + IcuRegex.Caseless(core) + ")" + NothingAfter;

    /// <summary>Removes the fillers of <paramref name="languages"/>, the languages the take may be in (see <see cref="Candidates"/>).</summary>
    public static string Remove(string text, IReadOnlyList<DictationLanguage> languages)
    {
        var patterns = Removable(languages);
        if (patterns.Count == 0) return text;
        var filler = Word(string.Join("|", patterns));
        var fillerOrAh = Word(string.Join("|", [.. patterns, Ah]));
        if (!RegexCache.Contains(text, filler, caseInsensitive: true)
            && !RegexCache.Contains(text, ",\\s*" + Word(Ah) + "\\s*,", caseInsensitive: true)
            && !RegexCache.Contains(text, "(?:^|[.!?]\\s+)" + Word(Ah) + "\\s*,", caseInsensitive: true))
            return text;

        var run = fillerOrAh + "(?:\\s*,?\\s*" + fillerOrAh + ")*";
        var s = text;
        // ", um," keeps one comma: the speaker may have meant one there.
        s = Replace(s, ",\\s*" + run + "\\s*,", ",");
        // A sentence that is nothing but fillers ("Uh.") goes entirely.
        // ("Ah!" alone is an exclamation and stays.)
        var pureRun = filler + "(?:\\s*,?\\s*" + filler + ")*";
        s = Replace(s, "(^|[.!?]\\s+)" + pureRun + "\\s*[.!?]+\\s*", "$1");
        // A sentence opening with fillers loses them and their comma.
        // "ah" only counts here when a comma follows it.
        s = Replace(s, "(^|[.!?]\\s+)" + run + "\\s*,\\s*", "$1");
        s = Replace(s, "(^|[.!?]\\s+)" + pureRun + "\\s*,?\\s*", "$1");
        // Any other filler, mid or end of sentence ("ah" stays here: it may be a real word).
        s = Replace(s, "\\s*" + filler, "");
        return Tidy(s);
    }

    /// <summary>
    /// Verbal fillers per language: phrases that are filler only when commas set them apart.
    /// Longest first, so "ну типа" goes whole before "типа" is tried.
    /// </summary>
    internal static string[] Verbal(DictationLanguage language) => language switch
    {
        DictationLanguage.English => ["you\\s+know", "I\\s+mean", "basically", "like"],
        DictationLanguage.Russian => ["ну\\s+короче", "ну\\s+типа", "в\\s+общем", "как\\s+бы", "короче", "знаешь", "типа"],
        DictationLanguage.Finnish => ["niin\\s+kuin", "tavallaan", "silleen", "niinku", "tota"],
        _ => [],
    };

    /// <summary>
    /// Conjunctions that may stand before a verbal filler set apart by commas ("and, you know,
    /// then"); the filler and both commas go, so no stray comma is left after the conjunction.
    /// </summary>
    internal static string[] Conjunctions(DictationLanguage language) => language switch
    {
        DictationLanguage.English => ["and", "but", "or", "so", "because", "then"],
        DictationLanguage.Russian => ["и", "а", "но", "или"],
        DictationLanguage.Finnish => ["ja", "mutta", "tai", "eli"],
        _ => [],
    };

    /// <summary>
    /// Removes verbal fillers ("you know", "I mean", "like", "типа", "niinku") of
    /// <paramref name="languages"/>, the languages the take may be in, but only where punctuation
    /// marks them as filler:
    /// - between commas: "It is, you know, fine." -> "It is, fine."; after a conjunction the comma
    ///   goes too: "and, you know, then" -> "and then"
    /// - opening a sentence with a comma after it and more words following: "I mean, it works."
    /// - closing a sentence after a comma: "It works, you know." -> "It works."
    /// A bare word is never touched: "I like apples" and "looks like a bug" stay as they are.
    /// Quoted text is never touched. Text without a match comes back code unit for code unit.
    /// </summary>
    public static string RemoveVerbal(string text, IReadOnlyList<DictationLanguage> languages)
    {
        var seen = new HashSet<string>();
        var phrases = languages.SelectMany(Verbal).Where(seen.Add).ToList();
        if (phrases.Count == 0) return text;
        var joins = languages.SelectMany(Conjunctions).ToList();
        var phrase = "(?:" + IcuRegex.Caseless(string.Join("|", phrases)) + ")";
        var run = phrase + "(?:\\s*,\\s*" + phrase + ")*";
        var between = ",\\s*" + run + "\\s*,";
        var opener = "(^|[.!?]\\s+)" + run + "\\s*,\\s*(?=" + IcuRegex.LetterOrDigit("") + ")";
        var closer = ",\\s*" + run + "(?=[.!?]|$)";
        // Each part between quotations is cleaned on its own. A part after a quotation gets a
        // stand-in for it in front, so its comma, space and lower case are not taken for the
        // start of the text; the spaces before the next quotation are put back after the tidying.
        const string standIn = "\"Q\"";
        var before = "";
        return TextTidy.OutsideQuotedRuns(text, part =>
        {
            var s = before + part;
            int start = before.Length;
            before = standIn;
            if (!new[] { between, opener, closer }.Any(p => RegexCache.Contains(s, p, caseInsensitive: true))) return part;

            if (joins.Count > 0)
            {
                var join = "(?<!" + IcuRegex.LetterOrDigit("") + ")(" + IcuRegex.Caseless(string.Join("|", joins)) + ")";
                s = Replace(s, join + "\\s*" + between + "\\s*", "$1 ");
            }
            s = Replace(s, between, ",");
            s = Replace(s, opener, "$1");
            s = Replace(s, closer, "");
            return Tidy(s)[start..] + Replace(part, "(?s)^.*[^\\p{Zs}\\t]", "");
        });
    }

    /// <summary>Tidies what a removal left behind and capitalises sentence starts again.</summary>
    private static string Tidy(string text)
    {
        var s = text;
        s = Replace(s, "\\s+([,.;:!?])", "$1");          // "go ." -> "go."
        s = Replace(s, ",(?:\\s*,)+", ",");               // ", ," -> ","
        s = Replace(s, ",\\s*([.!?])", "$1");             // "go, ." -> "go."
        s = Replace(s, "([.!?])\\s+[.!?,;]+(?=\\s|$)", "$1"); // a sentence that was only "Uh."
        s = Replace(s, "^[\\s,;.!?]+", "");                // leftovers at the very start
        s = Replace(s, " {2,}", " ");
        s = SwiftText.TrimSpacesAndTabs(s);
        if (!SwiftText.Characters(s).Any(c => SwiftText.IsLetter(c) || SwiftText.IsNumber(c))) return "";
        return TextTidy.CapitalizeSentences(s);
    }

    private static string Replace(string s, string pattern, string replacement) => RegexCache.Replace(s, pattern, replacement, caseInsensitive: true);
}
