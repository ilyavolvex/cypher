using System.Globalization;
using System.Text;

namespace Cypher.Core;

/// <summary>
/// The Mac rules are written against Swift's String, which is a sequence of Characters (extended
/// grapheme clusters: "e" plus a combining accent, or a whole emoji with skin tone, is one
/// Character), while a C# string is a sequence of UTF-16 code units. This class gives the port
/// Swift's view: text elements stand in for Characters, and a Character's properties and case
/// mappings come from tables generated from Swift itself (SwiftCharacterTables.g.cs). That keeps
/// the rules free of the current culture (the Turkish i) and of the platform's Unicode data.
/// </summary>
internal static class SwiftText
{
    /// <summary>The Characters of <paramref name="text"/>, in order.</summary>
    public static List<string> Characters(string text)
    {
        var list = new List<string>();
        var e = StringInfo.GetTextElementEnumerator(text);
        while (e.MoveNext()) list.Add((string)e.Current);
        return list;
    }

    public static string? Last(string text)
    {
        if (text.Length == 0) return null;
        var c = Characters(text);
        return c[^1];
    }

    public static string? First(string text) =>
        text.Length == 0 ? null : text[..StringInfo.GetNextTextElementLength(text)];

    /// <summary>Swift's <c>split(whereSeparator:)</c> over Characters: runs between separators, empty runs left out.</summary>
    public static List<string> Split(string text, Func<string, bool> isSeparator)
    {
        var runs = new List<string>();
        var run = new StringBuilder();
        foreach (var c in Characters(text))
        {
            if (isSeparator(c))
            {
                if (run.Length > 0) runs.Add(run.ToString());
                run.Clear();
            }
            else run.Append(c);
        }
        if (run.Length > 0) runs.Add(run.ToString());
        return runs;
    }

    // Character properties. Swift judges every one of them by the first scalar of the Character.

    public static bool IsLetter(string c) => InRanges(SwiftCharacterTables.Letter, FirstScalar(c));
    public static bool IsNumber(string c) => InRanges(SwiftCharacterTables.Number, FirstScalar(c));
    public static bool IsWhitespace(string c) => InRanges(SwiftCharacterTables.Whitespace, FirstScalar(c));
    public static bool IsNewline(string c) => InRanges(SwiftCharacterTables.Newline, FirstScalar(c));

    /// <summary>
    /// Swift's Character.isUppercase: a one-scalar Character by Swift's table; a longer one
    /// ("E" plus a combining accent) when upper-casing leaves it unchanged and lower-casing does not.
    /// </summary>
    public static bool IsUppercase(string c)
    {
        if (Rune.GetRuneAt(c, 0).Utf16SequenceLength == c.Length)
            return InRanges(SwiftCharacterTables.Uppercase, FirstScalar(c));
        return CanonicallyEqual(Uppercased(c), c) && !CanonicallyEqual(Lowercased(c), c);
    }

    /// <summary>Swift's String.uppercased(): the full mapping of each scalar, so "ß" becomes "SS".</summary>
    public static string Uppercased(string text) => Map(text, UppercaseMap);

    /// <summary>Swift's String.lowercased(): the full mapping of each scalar, so "İ" becomes "i" plus a combining dot.</summary>
    public static string Lowercased(string text) => Map(text, LowercaseMap);

    /// <summary>
    /// Swift compares Strings by canonical equivalence: a precomposed "é" equals "e" plus a
    /// combining accent. Comparing the NFC forms gives the same answer.
    /// </summary>
    public static string Canonical(string text) => text.Normalize(NormalizationForm.FormC);

    public static bool CanonicallyEqual(string a, string b) => string.Equals(Canonical(a), Canonical(b), StringComparison.Ordinal);

    /// <summary>A set of Strings that matches the way a Swift Set&lt;String&gt; finds its members.</summary>
    public static readonly IEqualityComparer<string> CanonicalComparer = new CanonicalEquality();

    /// <summary>
    /// Foundation's CharacterSet.whitespaces (spaces and tab, no line breaks), used by
    /// <c>trimmingCharacters(in: .whitespaces)</c>.
    /// </summary>
    public static string TrimSpacesAndTabs(string text)
    {
        static bool Blank(char ch) => ch == '\t' || CharUnicodeInfo.GetUnicodeCategory(ch) == UnicodeCategory.SpaceSeparator;
        int start = 0, end = text.Length;
        while (start < end && Blank(text[start])) start++;
        while (end > start && Blank(text[end - 1])) end--;
        return text[start..end];
    }

    private static int FirstScalar(string c) => Rune.GetRuneAt(c, 0).Value;

    private static bool InRanges(int[] ranges, int value)
    {
        // Pairs of first and last; find the last pair whose first is at or below the value.
        int lo = 0, hi = ranges.Length / 2 - 1, found = -1;
        while (lo <= hi)
        {
            int mid = (lo + hi) / 2;
            if (ranges[mid * 2] <= value) { found = mid; lo = mid + 1; }
            else hi = mid - 1;
        }
        return found >= 0 && value <= ranges[found * 2 + 1];
    }

    private static readonly Dictionary<int, string> UppercaseMap = BuildMap(SwiftCharacterTables.UppercaseMapping);
    private static readonly Dictionary<int, string> LowercaseMap = BuildMap(SwiftCharacterTables.LowercaseMapping);

    private static Dictionary<int, string> BuildMap(int[] table)
    {
        var map = new Dictionary<int, string>();
        for (int i = 0; i < table.Length;)
        {
            int scalar = table[i], count = table[i + 1];
            var sb = new StringBuilder();
            for (int k = 0; k < count; k++) sb.Append(new Rune(table[i + 2 + k]).ToString());
            map[scalar] = sb.ToString();
            i += 2 + count;
        }
        return map;
    }

    private static string Map(string text, Dictionary<int, string> map)
    {
        var sb = new StringBuilder(text.Length);
        foreach (var r in text.EnumerateRunes())
        {
            if (map.TryGetValue(r.Value, out var mapped)) sb.Append(mapped);
            else sb.Append(r.ToString());
        }
        return sb.ToString();
    }

    private sealed class CanonicalEquality : IEqualityComparer<string>
    {
        public bool Equals(string? x, string? y) => x is null || y is null ? x == y : CanonicallyEqual(x, y);
        public int GetHashCode(string s) => StringComparer.Ordinal.GetHashCode(Canonical(s));
    }
}
