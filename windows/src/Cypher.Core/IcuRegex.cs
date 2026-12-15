using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;

namespace Cypher.Core;

/// <summary>
/// Makes a .NET regex match what the Mac app's NSRegularExpression (ICU) matches with
/// <c>.caseInsensitive</c>. The pattern syntax the rules use means the same in both; the
/// matching does not, in three places, each measured over every Unicode scalar:
/// - ICU matches letters by case folding, .NET by a narrower table: "σ" finds "ς", "s" finds
///   "ſ", "µ" finds "μ" only in ICU, and .NET never folds letters outside the BMP. The literal
///   letters of a pattern get ICU's extra matches spelled out (<see cref="Caseless"/>).
/// - ICU's case-insensitive \p{L} also holds U+0345 (a combining mark that folds to iota).
/// - .NET classes see UTF-16 code units, so \p{L} and \p{N} never match a letter or digit
///   outside the BMP; ICU sees scalars. <see cref="LetterOrDigit"/> covers both.
/// .NET's case-insensitive matches are a subset of ICU's for every scalar (checked when the
/// table is generated), so IgnoreCase plus the spelled-out extras gives ICU's set exactly.
/// </summary>
internal static class IcuRegex
{
    /// <summary>The options every rule pattern runs with: case-insensitive, never by the current culture.</summary>
    public const RegexOptions Options = RegexOptions.IgnoreCase | RegexOptions.CultureInvariant;

    /// <summary>
    /// <paramref name="pattern"/> with every literal letter that ICU matches more widely than .NET
    /// replaced by an alternation of ICU's matches. Escapes and bracketed classes are left as
    /// they are; the rule patterns keep no cased letters inside classes.
    /// </summary>
    public static string Caseless(string pattern)
    {
        var sb = new StringBuilder(pattern.Length);
        for (int i = 0; i < pattern.Length;)
        {
            char ch = pattern[i];
            if (ch == '\\')
            {
                // An escape: \s, \., \p{L}. Copied whole.
                int end = i + 2;
                if (pattern[i + 1] is 'p' or 'P' && end < pattern.Length && pattern[end] == '{')
                    end = pattern.IndexOf('}', end) + 1;
                sb.Append(pattern, i, end - i);
                i = end;
            }
            else if (ch == '[')
            {
                int end = ClassEnd(pattern, i);
                sb.Append(pattern, i, end - i);
                i = end;
            }
            else
            {
                var rune = Rune.GetRuneAt(pattern, i);
                if (Extra.TryGetValue(rune.Value, out var alternatives)) sb.Append(alternatives);
                else sb.Append(rune.ToString());
                i += rune.Utf16SequenceLength;
            }
        }
        return sb.ToString();
    }

    /// <summary>
    /// A letter, a digit (what ICU's case-insensitive [\p{L}\p{N}] holds) or one of
    /// <paramref name="others"/>, as one regex atom that also matches surrogate pairs.
    /// </summary>
    public static string LetterOrDigit(string others) => "(?:[\\p{L}\\p{N}\u0345" + others + "]|" + AstralLetterOrDigit + ")";

    private static int ClassEnd(string pattern, int start)
    {
        int i = start + 1;
        if (i < pattern.Length && pattern[i] == '^') i++;
        if (i < pattern.Length && pattern[i] == ']') i++;
        while (pattern[i] != ']') i += pattern[i] == '\\' ? 2 : 1;
        return i + 1;
    }

    private static readonly Dictionary<int, string> Extra = BuildExtra();

    private static Dictionary<int, string> BuildExtra()
    {
        var map = new Dictionary<int, string>();
        var t = SwiftCharacterTables.IcuCaseless;
        for (int i = 0; i < t.Length;)
        {
            int scalar = t[i], count = t[i + 1];
            var parts = new List<string> { Regex.Escape(char.ConvertFromUtf32(scalar)) };
            for (int k = 0; k < count; k++) parts.Add(Regex.Escape(char.ConvertFromUtf32(t[i + 2 + k])));
            map[scalar] = "(?:" + string.Join("|", parts) + ")";
            i += 2 + count;
        }
        return map;
    }

    /// <summary>
    /// Every letter and digit outside the BMP as surrogate pairs: per high surrogate, a class of
    /// the low surrogates that complete a letter or digit; runs of high surrogates with the same
    /// class share one entry.
    /// </summary>
    private static readonly string AstralLetterOrDigit = BuildAstral();

    private static string BuildAstral()
    {
        var byHigh = new List<(char High, string Lows)>();
        for (int high = 0xD800; high <= 0xDBFF; high++)
        {
            var lows = new StringBuilder();
            int runStart = -1;
            for (int low = 0xDC00; low <= 0xE000; low++)
            {
                bool hit = low < 0xE000 && IsLetterOrDigit(char.ConvertToUtf32((char)high, (char)low));
                if (hit && runStart < 0) runStart = low;
                if (!hit && runStart >= 0)
                {
                    lows.Append(runStart == low - 1 ? $"\\u{runStart:X4}" : $"\\u{runStart:X4}-\\u{low - 1:X4}");
                    runStart = -1;
                }
            }
            if (lows.Length > 0) byHigh.Add(((char)high, lows.ToString()));
        }
        var parts = new List<string>();
        for (int i = 0; i < byHigh.Count;)
        {
            int j = i;
            while (j + 1 < byHigh.Count && byHigh[j + 1].High == byHigh[j].High + 1 && byHigh[j + 1].Lows == byHigh[i].Lows) j++;
            var highs = i == j ? $"\\u{(int)byHigh[i].High:X4}" : $"[\\u{(int)byHigh[i].High:X4}-\\u{(int)byHigh[j].High:X4}]";
            parts.Add(highs + "[" + byHigh[i].Lows + "]");
            i = j + 1;
        }
        return string.Join("|", parts);
    }

    private static bool IsLetterOrDigit(int scalar)
    {
        var category = Rune.GetUnicodeCategory(new Rune(scalar));
        return category <= UnicodeCategory.OtherLetter
               || category is UnicodeCategory.DecimalDigitNumber or UnicodeCategory.LetterNumber or UnicodeCategory.OtherNumber;
    }
}
