using System.Text;
using System.Text.RegularExpressions;

namespace Cypher.Core;

/// <summary>
/// Turns the spoken commands "new line" and "new paragraph" (Russian "новая строка", "новый
/// абзац") into line breaks.
///
/// Only a command that stands on its own counts: it must follow the start of the text, a line
/// break or a mark (. ? ! , : ;) and be followed by the end, a line break or a mark. Words in
/// normal prose ("add a new line of code", "look at the new paragraph") never match. Nor does a
/// command right after a determiner or ordinal such as "the" or "next", even with a mark between.
///
/// The mark before the command stays ("Hello, new line, world" -> "Hello,\nworld"); marks and
/// spaces after it go, because the engine puts them there for the pause around the command.
/// Capitals after the break are TextTidy's job.
/// </summary>
/// <remarks>Mac: SpokenFormatting.swift.</remarks>
public static class SpokenFormatting
{
    /// <summary>Words after which "new line" is part of the sentence, not a command.</summary>
    internal static readonly string[] Determiners =
        ["a", "an", "the", "this", "that", "my", "your", "our", "one", "each", "every", "next", "first", "last", "second", "third"];

    /// <summary>
    /// The commands of one language and what they become. Paragraph first: one pass tries the
    /// alternatives in order.
    /// </summary>
    private static (string Phrase, string Output)[] Commands(DictationLanguage language) => language switch
    {
        DictationLanguage.English => [("new\\s+paragraph", "\n\n"), ("new\\s+line", "\n")],
        DictationLanguage.Russian => [("новый\\s+абзац", "\n\n"), ("новая\\s+строка", "\n")],
        _ => [],
    };

    /// <summary>
    /// A determiner right before the leading mark: "the, new line" is prose, not a command. The
    /// Mac's "(?:^|[^\p{L}])" before the word, written as a lookbehind so a letter outside the
    /// BMP counts as a letter here too.
    /// </summary>
    private static readonly string DeterminerEnd =
        "(?<!" + IcuRegex.Letter("") + ")(?:" + IcuRegex.Caseless(string.Join("|", Determiners)) + ")$";

    /// <summary><paramref name="languages"/> are the languages the take may be in (see <see cref="Fillers.Candidates"/>).</summary>
    public static string Apply(string text, IReadOnlyList<DictationLanguage> languages)
    {
        var rules = new[] { DictationLanguage.English, DictationLanguage.Russian }.Where(languages.Contains).SelectMany(Commands).ToList();
        if (rules.Count == 0) return text;
        var s = text;
        foreach (var rule in rules)
        {
            var phrase = IcuRegex.Caseless(rule.Phrase);
            if (!RegexCache.Contains(s, phrase, caseInsensitive: true)) continue;
            var regex = RegexCache.Get("(^|\\n|[.?!,:;])[ \\t]*" + phrase + "[ \\t]*(?:[.?!,:;]+[ \\t]*|(?=\\n)|$)", caseInsensitive: true);
            // One command's trailing mark is the next one's leading boundary, so a pass cannot see
            // two in a row: repeat until nothing changes.
            while (true)
            {
                var next = new StringBuilder();
                int cursor = 0;
                foreach (Match match in regex.Matches(s))
                {
                    var boundary = match.Groups[1];
                    var before = s[..boundary.Index];
                    next.Append(s, cursor, match.Index - cursor);
                    bool isMark = boundary.Length > 0 && boundary.Value != "\n";
                    if (isMark && RegexCache.Contains(before, DeterminerEnd, caseInsensitive: true))
                        next.Append(match.Value);
                    else
                        next.Append(boundary.Value).Append(rule.Output);
                    cursor = match.Index + match.Length;
                }
                next.Append(s, cursor, s.Length - cursor);
                var updated = next.ToString();
                if (updated == s) break;
                s = updated;
            }
        }
        return s;
    }
}
