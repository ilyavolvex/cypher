using System.Text;
using System.Text.RegularExpressions;

namespace Cypher.Core;

/// <summary>
/// Removes accidental repeats: a word or a phrase of two or three words said twice or more in a
/// row ("I I think", "I must, I must check"). The first copy is kept with its casing, so a
/// capitalised sentence start or a dictionary spelling survives; punctuation after the last copy
/// stays where it was.
///
/// Repeats are only collapsed within one clause: copies may be separated by spaces and at most
/// one comma, so a ".", "?", "!", ":", ";" or a line break between them always blocks ("No. No,
/// wait." stays). Tokens with digits are never part of a repeat ("5 5", "20 20"), nothing inside
/// quotation marks is touched, and single words people double on purpose or by grammar ("had
/// had", "that that", "very very", "да да") are kept. Text without a repeat comes back unchanged.
/// </summary>
/// <remarks>Mac: Stutters.swift. The patterns are its ICU patterns, with <see cref="IcuRegex"/> classes.</remarks>
public static class Stutters
{
    /// <summary>Between two copies: spaces with at most one comma. Never a newline or another mark.</summary>
    private const string Gap = "[ \\t]*,?[ \\t]+";

    /// <summary>
    /// By phrase length: the phrase, then one or more copies of it, each copy a whole word at its
    /// end. A word is letters and apostrophes only, so a token with a digit never matches; no copy
    /// starts or ends next to another word character or a hyphen ("что что-то" is no repeat).
    /// Built once, in two forms: with the letters
    /// outside the BMP, and without them for text that has none (exact there, and about twenty
    /// times faster, since the surrogate pair classes are long).
    /// </summary>
    private static string[] BuildPatterns(bool bmpOnly)
    {
        var word = IcuRegex.Letter("'\u2019", bmpOnly) + "+";
        var before = "(?<!" + IcuRegex.LetterOrDigit("'\u2019-", bmpOnly) + ")";
        var after = "(?!" + IcuRegex.LetterOrDigit("'\u2019-", bmpOnly) + ")";
        return [.. Enumerable.Range(0, 4).Select(length =>
            before + "(" + word + string.Concat(Enumerable.Repeat("[ \\t]+" + word, Math.Max(0, length - 1))) + ")(?:" + Gap + "\\1" + after + ")+")];
    }

    private static readonly string[] Patterns = BuildPatterns(bmpOnly: false);
    private static readonly string[] BmpPatterns = BuildPatterns(bmpOnly: true);

    /// <summary>
    /// Single words doubled on purpose (emphasis, laughter, sounds) or by grammar. A repeated
    /// phrase of two or three words is a stutter unless every word of it is listed here ("no no no
    /// no"). "can" is deliberately not listed: "I can can do it" is a stutter.
    /// </summary>
    internal static readonly string[] LatinDoubles =
    [
        "had", "that", "very", "really", "so", "no", "yes", "ha", "bye", "blah", "fifty", "night", "tap",
        "knock", "boom", "tsk", "tut", "la", "na", "ma", "pa", "cha",
        "much", "many", "long", "far", "way", "yeah", "okay", "ok", "wait", "now", "never", "again", "more",
    ];
    internal static readonly string[] CyrillicDoubles =
    [
        "да", "нет", "очень", "чуть", "еле", "вот", "так", "ну", "ай", "ха", "ой", "ух", "ох", "фу", "ага", "ого",
        "бай", "тук", "тик", "ля",
    ];
    internal static readonly string[] FinnishDoubles = ["no", "niin", "joo", "ei", "tosi", "ihan", "ha", "juu", "kyllä"];
    internal static readonly string[] GermanDoubles = ["ja", "nein", "sehr", "so", "ha", "na", "da"];

    /// <summary>
    /// The protected doubles for the languages the take may be in. The Latin list is the default
    /// for every language and always included: takes in any language can carry English words,
    /// and its words are Latin letters, so they cannot collide with Cyrillic or Greek text.
    /// Cyrillic languages add the Cyrillic list, Finnish and German add their own.
    /// </summary>
    internal static HashSet<string> ProtectedDoubles(IReadOnlyList<DictationLanguage> languages)
    {
        var words = new HashSet<string>(LatinDoubles, SwiftText.CanonicalComparer);
        foreach (var language in languages)
        {
            if (language.Script() == Script.Cyrillic) words.UnionWith(CyrillicDoubles);
            if (language == DictationLanguage.Finnish) words.UnionWith(FinnishDoubles);
            if (language == DictationLanguage.German) words.UnionWith(GermanDoubles);
        }
        return words;
    }

    /// <summary>
    /// Collapses repeats in <paramref name="text"/>. <paramref name="languages"/> are the languages
    /// the take may be in (see <see cref="Fillers.Candidates"/>); they only choose which doubles
    /// are kept. <paramref name="written"/> are the dictionary spellings: a repeat inside one of
    /// them ("Duran Duran") is the name, not a stutter.
    /// </summary>
    public static string Remove(string text, IReadOnlyList<DictationLanguage> languages, IEnumerable<string>? written = null)
    {
        var protectedWords = ProtectedDoubles(languages);
        var names = (written ?? []).Select(w => " " + SwiftText.Lowercased(w) + " ").ToList();
        // Quoted runs are left out, so a repeat never reaches into or across a quotation.
        return TextTidy.OutsideQuotedRuns(text, part => Collapse(part, protectedWords, names));
    }

    /// <summary>
    /// Longest phrases first (three words, then two, then one), repeated until nothing changes,
    /// so "I I I think" and nested repeats end as one copy. <paramref name="names"/> are the
    /// dictionary spellings in lower case with a space on each side.
    /// </summary>
    private static string Collapse(string text, HashSet<string> protectedWords, List<string> names)
    {
        var patterns = text.Any(char.IsSurrogate) ? Patterns : BmpPatterns;
        var current = text;
        while (true)
        {
            var next = current;
            foreach (int length in (int[])[3, 2, 1])
            {
                var source = next;
                var output = new StringBuilder();
                int cursor = 0;
                // Matched on the folded text for ICU's case-insensitive "\1"; cut from the original.
                foreach (Match match in RegexCache.Get(patterns[length], caseInsensitive: true).Matches(IcuRegex.FoldForBackreference(source)))
                {
                    var first = source.Substring(match.Groups[1].Index, match.Groups[1].Length);
                    output.Append(source, cursor, match.Index - cursor);
                    // A protected single word keeps all its copies.
                    var whole = source.Substring(match.Index, match.Length);
                    output.Append(IsIntended(whole, first, length, protectedWords, names) ? whole : first);
                    cursor = match.Index + match.Length;
                }
                output.Append(source, cursor, source.Length - cursor);
                next = output.ToString();
            }
            if (next == current) return current;
            current = next;
        }
    }

    /// <summary>
    /// Whether a found repeat (<paramref name="whole"/>, made of copies of <paramref name="first"/>,
    /// <paramref name="length"/> words each) was meant:
    /// - every word of it is a protected double ("no no", "ha ha ha ha", "had had")
    /// - one word, every copy capitalised and longer than one letter: a name ("Bora Bora"),
    ///   while "I I" and "The the" are stutters. A word with an apostrophe is no name here:
    ///   "I'm" is always capitalised, so "I'm I'm" is a stutter
    /// - it is part of a dictionary spelling ("Duran Duran")
    /// </summary>
    internal static bool IsIntended(string whole, string first, int length, HashSet<string> protectedWords, List<string> names)
    {
        var words = SwiftText.Split(whole, c => c == " " || c == "\t" || c == ",");
        if (SwiftText.Split(first, c => c == " " || c == "\t").All(w => protectedWords.Contains(SwiftText.Lowercased(w)))) return true;
        bool hasApostrophe = first.Contains('\'') || first.Contains('\u2019');
        if (length == 1 && SwiftText.Characters(first).Count > 1 && !hasApostrophe && words.All(w => SwiftText.IsUppercase(SwiftText.First(w)!))) return true;
        var spoken = SwiftText.Canonical(" " + SwiftText.Lowercased(string.Join(" ", words)) + " ");
        return names.Any(n => SwiftText.Canonical(n).Contains(spoken, StringComparison.Ordinal));
    }
}
