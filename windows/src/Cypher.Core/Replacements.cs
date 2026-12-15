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
}

/// <summary>Applies dictionary entries to a finished transcript.</summary>
public static class Replacements
{
    /// <summary>
    /// Replaces every whole-word, case-insensitive match of an entry's heard phrase (and of its
    /// written form, so casing gets normalised) with the written form. Longer phrases go first so
    /// "Maria Lindqvist" is not split by a shorter "Maria" entry.
    /// </summary>
    public static string Apply(string text, IEnumerable<DictionaryEntry> entries)
    {
        var rules = new List<(string Pattern, string Written)>();
        foreach (var entry in entries)
        {
            var written = entry.Written.Trim();
            if (written.Length == 0) continue;
            foreach (var phrase in new[] { entry.Heard, written })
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
        Regex regex;
        try { regex = new Regex(pattern, IcuRegex.Options); }
        catch (ArgumentException) { return text; }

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
