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
    /// <paramref name="bmpOnly"/> leaves the surrogate pairs out: exact for text without any, and
    /// far faster, since the pair alternation is long.
    public static string LetterOrDigit(string others, bool bmpOnly = false) =>
        bmpOnly ? "[\\p{L}\\p{N}\u0345" + others + "]" : "(?:[\\p{L}\\p{N}\u0345" + others + "]|" + AstralLetterOrDigit + ")";

    /// <summary>
    /// A letter (what ICU's case-insensitive [\p{L}] holds, so U+0345 too) or one of
    /// <paramref name="others"/>, as one regex atom that also matches surrogate pairs (unless
    /// <paramref name="bmpOnly"/>, see <see cref="LetterOrDigit"/>).
    /// </summary>
    public static string Letter(string others, bool bmpOnly = false) =>
        bmpOnly ? "[\\p{L}\u0345" + others + "]" : "(?:[\\p{L}\u0345" + others + "]|" + AstralLetter + ")";

    /// <summary><see cref="LetterOrDigit"/> for a case-sensitive pattern, where ICU's \p{L} has no U+0345.</summary>
    public static string LetterOrDigitExact(string others) => "(?:[\\p{L}\\p{N}" + others + "]|" + AstralLetterOrDigit + ")";

    /// <summary><see cref="Letter"/> for a case-sensitive pattern, where ICU's \p{L} has no U+0345.</summary>
    public static string LetterExact(string others) => "(?:[\\p{L}" + others + "]|" + AstralLetter + ")";

    /// <summary>
    /// <paramref name="text"/> with every BMP letter that ICU matches caselessly beyond .NET
    /// (the <see cref="Caseless"/> table: "ς" and "σ", "ſ" and "s", the Kelvin sign and "k")
    /// replaced by one member of its group, code unit for code unit. A case-insensitive
    /// backreference ("\1") compares by ICU's folding on the Mac; .NET compares chars by its own
    /// narrower table, so a pattern with one runs on this text and cuts its results from the
    /// original, whose indices are the same.
    /// </summary>
    public static string FoldForBackreference(string text)
    {
        var chars = text.ToCharArray();
        bool changed = false;
        for (int i = 0; i < chars.Length; i++)
        {
            if (!BackreferenceFold.TryGetValue(chars[i], out var folded)) continue;
            chars[i] = folded;
            changed = true;
        }
        return changed ? new string(chars) : text;
    }

    private static readonly Dictionary<char, char> BackreferenceFold = BuildBackreferenceFold();

    private static Dictionary<char, char> BuildBackreferenceFold()
    {
        // Groups of BMP scalars that ICU treats as one letter, joined over the table's pairs.
        var group = new Dictionary<int, int>();
        int Find(int x) { while (group.TryGetValue(x, out var p) && p != x) x = p; return x; }
        var t = SwiftCharacterTables.IcuCaseless;
        for (int i = 0; i < t.Length;)
        {
            int scalar = t[i], count = t[i + 1];
            for (int k = 0; k < count; k++)
            {
                int other = t[i + 2 + k];
                if (scalar > 0xFFFF || other > 0xFFFF) continue;
                group.TryAdd(scalar, scalar);
                group.TryAdd(other, other);
                int a = Find(scalar), b = Find(other);
                if (a != b) group[Math.Max(a, b)] = Math.Min(a, b);
            }
            i += 2 + count;
        }
        // Each member maps to the lower case of its group's root, so the folded text stays letters.
        var map = new Dictionary<char, char>();
        foreach (var scalar in group.Keys)
        {
            char root = char.ToLowerInvariant((char)Find(scalar));
            if (root != scalar) map[(char)scalar] = root;
        }
        return map;
    }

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
    private static readonly string AstralLetterOrDigit = BuildAstral(IsLetterOrDigit);
    private static readonly string AstralLetter = BuildAstral(IsLetter);

    private static string BuildAstral(Func<int, bool> include)
    {
        var byHigh = new List<(char High, string Lows)>();
        for (int high = 0xD800; high <= 0xDBFF; high++)
        {
            var lows = new StringBuilder();
            int runStart = -1;
            for (int low = 0xDC00; low <= 0xE000; low++)
            {
                bool hit = low < 0xE000 && include(char.ConvertToUtf32((char)high, (char)low));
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

    private static bool IsLetter(int scalar) => Rune.GetUnicodeCategory(new Rune(scalar)) <= UnicodeCategory.OtherLetter;

    private static bool IsLetterOrDigit(int scalar)
    {
        var category = Rune.GetUnicodeCategory(new Rune(scalar));
        return category <= UnicodeCategory.OtherLetter
               || category is UnicodeCategory.DecimalDigitNumber or UnicodeCategory.LetterNumber or UnicodeCategory.OtherNumber;
    }
}
