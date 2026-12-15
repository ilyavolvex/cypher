using System.Text;
using System.Text.RegularExpressions;

namespace Cypher.Core;

/// <summary>
/// A deterministic, word-preserving tidy pass over the engine's text. It only touches spacing and
/// the case of the first letter of a sentence; it never adds, removes or reorders words.
/// </summary>
public static class TextTidy
{
    public static string Apply(string text)
    {
        // .NET's \s is the same set as ICU's (White_Space) when the pattern is not ECMAScript.
        var output = Regex.Replace(text, "\\s+", " ", RegexOptions.CultureInvariant);
        // "word ," -> "word,"  (a stray space before closing punctuation)
        output = Regex.Replace(output, " ([,.;:!?])", "$1", RegexOptions.CultureInvariant);
        output = SwiftText.TrimSpacesAndTabs(output);
        return CapitalizeSentences(output);
    }

    /// <summary>
    /// Upper-cases the first letter of the text and the first letter after ". ", "? " or "! ".
    /// Letters already upper case, and text after other marks (for example "e.g. this"), are only
    /// changed in the sentence-start positions named here.
    /// </summary>
    internal static string CapitalizeSentences(string text)
    {
        var result = new StringBuilder();
        bool atSentenceStart = true;
        string? previous = null;
        foreach (var ch in SwiftText.Characters(text))
        {
            if (atSentenceStart && SwiftText.IsLetter(ch))
            {
                // Swift's full mapping: a sentence opening with "ß" gets "SS", as on the Mac.
                result.Append(SwiftText.Uppercased(ch));
                atSentenceStart = false;
            }
            else
            {
                result.Append(ch);
                if (SwiftText.IsLetter(ch) || SwiftText.IsNumber(ch)) atSentenceStart = false;
            }
            if (ch == " " && previous is not null && (previous == "?" || previous == "!" || (previous == "." && !EndsWithAbbreviation(result.ToString()))))
                atSentenceStart = true;
            previous = ch;
        }
        return result.ToString();
    }

    /// <summary>
    /// True when the text before the trailing ". " is a short abbreviation like "e.g." or "Mr.",
    /// where the next word does not start a new sentence.
    /// </summary>
    private static bool EndsWithAbbreviation(string text)
    {
        var body = text[..^2]; // remove ". "
        var words = SwiftText.Split(body, c => c == " ");
        var lower = SwiftText.Lowercased(words.Count > 0 ? words[^1] : "");
        return Abbreviations.Contains(lower);
    }

    private static readonly HashSet<string> Abbreviations = ["e.g", "i.e", "etc", "vs", "mr", "mrs", "ms", "dr", "st"];
}
