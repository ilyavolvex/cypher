using System.Text;
using System.Text.Json.Serialization;
using System.Text.RegularExpressions;

namespace Cypher.Core;

/// <summary>One dictionary word: how it should be written, and optionally how the engine tends to hear it.</summary>
/// <param name="Written">The spelling that ends up in the text.</param>
/// <param name="Heard">What the engine produces instead. Empty means "only fix the spelling of <c>Written</c> itself".</param>
public sealed record DictionaryEntry(
    [property: JsonPropertyName("written"), JsonPropertyOrder(2), JsonRequired] string Written,
    [property: JsonPropertyName("heard"), JsonPropertyOrder(0), JsonRequired] string Heard = "")
{
    [JsonPropertyName("id"), JsonPropertyOrder(1), JsonRequired]
    public Guid Id { get; init; } = Guid.NewGuid();

    /// <summary>
    /// The ways the engine mishears the word: <see cref="Heard"/> split on commas, each piece
    /// trimmed, empty pieces dropped, and a piece that repeats an earlier one (ignoring case) left
    /// out. The stored <see cref="Heard"/> stays one string, so the dictionary file keeps its format.
    /// </summary>
    public IReadOnlyList<string> HeardAliases()
    {
        var seen = new HashSet<string>(SwiftText.CanonicalComparer);
        var aliases = new List<string>();
        foreach (var piece in Heard.Split(','))
        {
            // string.Trim removes exactly Foundation's whitespacesAndNewlines.
            var alias = piece.Trim();
            if (alias.Length == 0 || !seen.Add(SwiftText.Lowercased(alias))) continue;
            aliases.Add(alias);
        }
        return aliases;
    }

    /// <summary>
    /// This entry with the aliases of <paramref name="newHeard"/> (comma separated) added after its
    /// own, or null when <paramref name="newHeard"/> brings no alias the entry does not already have.
    /// Used when a word that is already in the list is added again with a new "Heard as".
    /// </summary>
    public DictionaryEntry? AddingAliases(string newHeard)
    {
        var current = HeardAliases();
        var known = new HashSet<string>(current.Select(SwiftText.Lowercased), SwiftText.CanonicalComparer);
        var added = new DictionaryEntry(Written, newHeard).HeardAliases().Where(a => !known.Contains(SwiftText.Lowercased(a))).ToList();
        if (added.Count == 0) return null;
        return this with { Heard = string.Join(", ", current.Concat(added)) };
    }
}

/// <summary>Applies dictionary entries to a finished transcript.</summary>
public static class Replacements
{
    /// <summary>
    /// The last dictionary pattern and its compiled form. The same dictionary gives the same
    /// pattern on every dictation and preview tick; an edited one replaces it, so old patterns
    /// do not pile up as they would in <see cref="RegexCache"/>.
    /// </summary>
    private static (string Pattern, Regex Regex)? _last;
    private static readonly Lock LastLock = new();

    private static Regex? Compiled(string pattern)
    {
        lock (LastLock)
        {
            if (_last is { } last && last.Pattern == pattern) return last.Regex;
            try
            {
                var regex = new Regex(pattern, IcuRegex.Options);
                _last = (pattern, regex);
                return regex;
            }
            catch (ArgumentException)
            {
                return null;
            }
        }
    }

    /// <summary>
    /// Replaces every whole-word, case-insensitive match of each of an entry's heard aliases (and
    /// of its written form, so casing gets normalised) with the written form. Longer phrases go
    /// first so "Maria Lindqvist" is not split by a shorter "Maria" entry.
    /// </summary>
    public static string Apply(string text, IEnumerable<DictionaryEntry> entries)
    {
        var rules = new List<(string Pattern, string Written)>();
        foreach (var entry in entries)
        {
            var written = entry.Written.Trim();
            if (written.Length == 0) continue;
            foreach (var phrase in entry.HeardAliases().Append(written))
            {
                var words = SwiftText.Split(phrase, SwiftText.IsWhitespace);
                if (words.Count == 0) continue;
                rules.Add((string.Join("\\s+", words.Select(EscapedPattern)), written));
            }
        }
        if (rules.Count == 0) return text;
        // Longest pattern first: the alternation tries them in order, so a longer phrase wins
        // over a shorter one starting at the same place. One pass means a replacement is never
        // rewritten again by another rule. Length in Characters and a stable sort, as on the
        // Mac: rules of equal length keep the order the entries were added in.
        rules = rules.OrderByDescending(r => SwiftText.Characters(r.Pattern).Count).ToList();
        var alternatives = string.Join("|", rules.Select(r => "(" + IcuRegex.Caseless(r.Pattern) + ")"));
        // Letters and digits on either side mean we are inside another word.
        var edge = IcuRegex.LetterOrDigit("");
        var pattern = "(?<!" + edge + ")(?:" + alternatives + ")(?!" + edge + ")";
        // Built from the user's words: without a usable pattern the text stays as it is.
        if (Compiled(pattern) is not { } regex) return text;

        var result = new StringBuilder();
        int cursor = 0;
        foreach (Match match in regex.Matches(text))
        {
            int group = Enumerable.Range(1, rules.Count).FirstOrDefault(g => match.Groups[g].Success);
            if (group == 0) continue;
            result.Append(text, cursor, match.Index - cursor);
            result.Append(rules[group - 1].Written);
            cursor = match.Index + match.Length;
        }
        result.Append(text, cursor, text.Length - cursor);
        return result.ToString();
    }

    /// <summary>
    /// NSRegularExpression.escapedPattern(for:): a backslash before \ * ? + [ ( ) { } ^ $ | . /
    /// and nothing else. The escaped length decides the rule order, so the set must match the Mac's.
    /// </summary>
    internal static string EscapedPattern(string text)
    {
        var sb = new StringBuilder(text.Length);
        foreach (var ch in text)
        {
            if ("\\*?+[(){}^$|./".Contains(ch)) sb.Append('\\');
            sb.Append(ch);
        }
        return sb.ToString();
    }
}
