using System.Text;
using System.Text.RegularExpressions;

namespace Cypher.Core;

/// <summary>
/// A deterministic, word-preserving tidy pass over the engine's text. It touches spacing,
/// broken punctuation, the standalone English "i" and the case of the first letter of a
/// sentence; it never adds, removes or reorders words. Line breaks (from a spoken "new line")
/// are kept.
/// </summary>
public static class TextTidy
{
    /// <summary>
    /// The final pass: spacing and punctuation, then "i" and sentence capitals.
    /// <paramref name="languages"/> are the languages the take may be in; <paramref name="keepCapitals"/>
    /// are dictionary spellings whose first letter must stay as written (for example "ffmpeg")
    /// even at a sentence start.
    /// </summary>
    public static string Apply(string text, IReadOnlyCollection<DictationLanguage>? languages = null, IReadOnlyCollection<string>? keepCapitals = null)
    {
        var output = NormalizeSpacingAndPunctuation(text);
        // Spaces at the ends go; a line break at either end was asked for and stays.
        output = Replace(output, "^ +| +$", "");
        if (CapitalizesI(languages ?? [])) output = CapitalizeI(output);
        return CapitalizeSentences(output, keepCapitals);
    }

    /// <summary>
    /// Spacing and punctuation only, with line breaks kept: runs of spaces and tabs become one
    /// space, spaces around a line break go, three or more line breaks become two, no space
    /// before closing marks or after opening brackets, doubled marks are reduced, and a letter
    /// glued to a ",", "?", "!" or ";" gets its space. Digits, decimals, URLs and paths are not
    /// touched ("3,500", "v1.2", "github.com", "a/b").
    /// </summary>
    public static string NormalizeSpacingAndPunctuation(string text)
    {
        // .NET's \s is the same set as ICU's (White_Space) when the pattern is not ECMAScript.
        var s = Replace(text, "[^\\S\\n]+", " ");         // any horizontal whitespace run -> one space
        s = Replace(s, " *\\n *", "\n");                  // " \n " -> "\n"
        s = Replace(s, "\\n{3,}", "\n\n");
        // "yes , really ." -> "yes, really.". Only a run of marks that ends the word: "cd ../src"
        // and ".5" are not punctuation.
        s = Replace(s, " +([,.;:!?)\\]}]+)(?=\\s|$|[\"\u201D\u00BB'\u2019])", "$1");
        s = Replace(s, "([(\\[{\u201C]) +", "$1");        // "( hello" -> "(hello"
        // Doubled marks. An ellipsis "..." and "?!" / "!?" are left alone; two dots only count
        // at the end of a word, so "../src" keeps its path.
        s = Replace(s, ",{2,}", ",");
        s = Replace(s, ",\\.", ".");
        s = DropCommaAfterDot(s);
        s = Replace(s, "(?<!\\.)\\.\\.(?!\\S)", ".");
        return SpaceAfterMarks(s);
    }

    /// <summary>
    /// ".," -> ".", unless the dot ends an abbreviation: a dotted form ("a.m.,", "U.S.,", "e.g.,",
    /// "т.д.,") or a word of <see cref="Abbreviations"/> ("etc.,"), or is part of an ellipsis ("...,").
    /// </summary>
    internal static string DropCommaAfterDot(string text)
    {
        if (!text.Contains(".,", StringComparison.Ordinal)) return text;
        var output = new StringBuilder();
        int cursor = 0;
        foreach (Match match in RegexCache.Get("([^\\s,]*)\\.,").Matches(text))
        {
            var word = match.Groups[1].Value;
            output.Append(text, cursor, match.Index - cursor);
            bool keep = word.Contains('.') || Abbreviations.Contains(SwiftText.Lowercased(word));
            output.Append(keep ? match.Value : word + ".");
            cursor = match.Index + match.Length;
        }
        return output.Append(text, cursor, text.Length - cursor).ToString();
    }

    /// <summary>
    /// <paramref name="transform"/> applied to the text outside quoted runs ("...", curly quotes,
    /// guillemets); the quoted runs stay exactly as they are.
    /// </summary>
    internal static string OutsideQuotedRuns(string text, Func<string, string> transform)
    {
        var output = new StringBuilder();
        int cursor = 0;
        foreach (Match match in RegexCache.Get(QuotedRun).Matches(text))
        {
            output.Append(transform(text[cursor..match.Index]));
            output.Append(match.Value);
            cursor = match.Index + match.Length;
        }
        return output.Append(transform(text[cursor..])).ToString();
    }

    /// <summary>A quoted run: straight quotes, curly quotes, guillemets.</summary>
    internal const string QuotedRun = "\"[^\"]*\"|\u201C[^\u201D]*\u201D|\u00AB[^\u00BB]*\u00BB";

    private static readonly string GluedMark = "[,?!;]" + IcuRegex.LetterExact("");
    private static readonly string MarkBeforeLetter = "([,?!;])(?=" + IcuRegex.LetterExact("") + ")";

    /// <summary>
    /// "Hello,world" -> "Hello, world", "Really?Yes" -> "Really? Yes". Word by word, skipping any
    /// word that looks like a URL, path, address or identifier, where these marks are syntax.
    /// </summary>
    internal static string SpaceAfterMarks(string text)
    {
        if (!RegexCache.Contains(text, GluedMark)) return text;
        return string.Join(" ", text.Split(' ').Select(token =>
            RegexCache.Contains(token, "[/\\\\@=&_]") ? token : Replace(token, MarkBeforeLetter, "$1 ")));
    }

    /// <summary>
    /// Languages in which a standalone "i" is a word of its own ("and" in Polish, Czech, Slovak,
    /// Croatian and Slovenian, "in" in Swedish and Danish, "the" in Italian). With any of them a
    /// candidate, "i" is left as it is.
    /// </summary>
    internal static readonly HashSet<DictationLanguage> LanguagesWithWordI =
    [
        DictationLanguage.Polish, DictationLanguage.Czech, DictationLanguage.Slovak, DictationLanguage.Croatian,
        DictationLanguage.Slovenian, DictationLanguage.Swedish, DictationLanguage.Danish, DictationLanguage.Italian,
    ];

    internal static bool CapitalizesI(IReadOnlyCollection<DictationLanguage> languages) =>
        languages.Contains(DictationLanguage.English) && !languages.Any(LanguagesWithWordI.Contains);

    /// <summary>
    /// The English pronoun written in lower case, alone or as "i'm", "i've", "i'll", "i'd". Not
    /// part of a longer word, a path, a URL or an identifier ("x.i", "i.e.", "pi"), and not
    /// directly inside quotes.
    /// </summary>
    internal static readonly string LowerI =
        "(?<!" + IcuRegex.LetterOrDigitExact("_./\\\\@'\u2019\"\u201C\u00AB-") + ")i(?=(?:['\u2019](?:m|ve|ll|d))?(?!"
        + IcuRegex.LetterOrDigitExact("_/\\\\@'\u2019\"\u201D\u00BB-") + ")(?!\\." + IcuRegex.LetterOrDigitExact("") + "))";

    // Case-sensitive on purpose: only the lower-case "i" is a candidate.
    internal static string CapitalizeI(string text) => OutsideQuotedRuns(text, part => RegexCache.Replace(part, LowerI, "I"));

    /// <summary>
    /// Upper-cases the first letter of the text and the first letter after ". ", "? ", "! " or a
    /// line break. Letters already upper case, and text after other marks (for example "e.g.
    /// this"), are only changed in the sentence-start positions named here. A word with a capital
    /// inside ("macOS", "iPhone", "eBay") or a dictionary spelling in <paramref name="keepCapitals"/>
    /// keeps its first letter as written.
    /// </summary>
    internal static string CapitalizeSentences(string text, IReadOnlyCollection<string>? keepCapitals = null)
    {
        var chars = SwiftText.Characters(text);
        var result = new StringBuilder();
        bool atSentenceStart = true;
        string? previous = null;
        for (int index = 0; index < chars.Count; index++)
        {
            var ch = chars[index];
            if (atSentenceStart && SwiftText.IsLetter(ch))
            {
                // Swift's full mapping: a sentence opening with "ß" gets "SS", as on the Mac.
                result.Append(KeepsFirstLetter(chars, index, keepCapitals) ? ch : SwiftText.Uppercased(ch));
                atSentenceStart = false;
            }
            else
            {
                result.Append(ch);
                if (SwiftText.IsLetter(ch) || SwiftText.IsNumber(ch)) atSentenceStart = false;
            }
            if (ch == "\n")
                atSentenceStart = true;
            else if (ch == " " && previous is not null
                     && (previous == "?" || previous == "!" || (previous == "." && !EndsWithAbbreviation(result.ToString(), index + 1 < chars.Count ? chars[index + 1] : null))))
                atSentenceStart = true;
            previous = ch;
        }
        return result.ToString();
    }

    /// <summary>
    /// Whether the word starting at <paramref name="index"/> must keep its first letter: it has an
    /// upper-case letter after the first, or it is (or starts) a dictionary spelling.
    /// </summary>
    private static bool KeepsFirstLetter(List<string> chars, int index, IReadOnlyCollection<string>? keepCapitals)
    {
        int end = index;
        while (end < chars.Count && (SwiftText.IsLetter(chars[end]) || SwiftText.IsNumber(chars[end]) || chars[end] == "'" || chars[end] == "\u2019")) end++;
        if (chars.Skip(index + 1).Take(end - index - 1).Any(SwiftText.IsUppercase)) return true;
        if (keepCapitals is null || keepCapitals.Count == 0) return false;
        // Swift compares Strings by canonical equivalence, prefixes included.
        var word = SwiftText.Canonical(string.Concat(chars.Skip(index).Take(end - index)));
        return keepCapitals.Any(k =>
        {
            var c = SwiftText.Canonical(k);
            return c == word || c.StartsWith(word + " ", StringComparison.Ordinal);
        });
    }

    /// <summary>
    /// Words before a ". " that are abbreviations, after which the next word does not start a
    /// new sentence. Compared in lower case.
    /// </summary>
    internal static readonly HashSet<string> Abbreviations = new(
    [
        "e.g", "i.e", "etc", "vs", "mr", "mrs", "ms", "dr", "st",
        "fig", "inc", "ltd", "prof", "jr", "sr", "no", "vol", "approx",
        "т.д", "т.п", "т.е", "др", "г", "ул",
    ], SwiftText.CanonicalComparer);

    /// <summary>
    /// Abbreviations that are also ordinary words ("The answer is no."): they only count before a
    /// number ("see no. 5", "vol. 2", "fig. 3").
    /// </summary>
    internal static readonly HashSet<string> NumberAbbreviations = new(["no", "vol", "fig"], SwiftText.CanonicalComparer);

    /// <summary>
    /// True when the text before the trailing ". " is a short abbreviation like "e.g." or "Mr.".
    /// <paramref name="next"/> is the character after the space.
    /// </summary>
    private static bool EndsWithAbbreviation(string text, string? next)
    {
        var body = text[..^2]; // remove ". "
        var words = SwiftText.Split(body, c => c == " " || c == "\n");
        var lower = SwiftText.Lowercased(words.Count > 0 ? words[^1] : "");
        if (!Abbreviations.Contains(lower)) return false;
        return !NumberAbbreviations.Contains(lower) || (next is not null && SwiftText.IsNumber(next));
    }

    private static string Replace(string s, string pattern, string template) => RegexCache.Replace(s, pattern, template);
}
