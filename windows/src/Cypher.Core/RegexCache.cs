using System.Collections.Concurrent;
using System.Text.RegularExpressions;

namespace Cypher.Core;

/// <summary>
/// Compiled regular expressions, kept for reuse (Mac: RegexCache.swift). Building a pattern with
/// Unicode classes costs far more than matching it, and the text rules run the same few dozen
/// patterns on every dictation and every live preview tick. The set of patterns is small and
/// fixed (one per rule and language combination), so the cache never needs trimming.
/// </summary>
/// <remarks>
/// Patterns arrive already translated for .NET (<see cref="IcuRegex"/>); the cache only adds the
/// options: case-insensitive as the Mac's <c>.caseInsensitive</c>, and never by the current culture.
/// </remarks>
internal static class RegexCache
{
    private static readonly ConcurrentDictionary<(string Pattern, bool CaseInsensitive), Regex> Compiled = new();

    public static Regex Get(string pattern, bool caseInsensitive = false) =>
        Compiled.GetOrAdd((pattern, caseInsensitive),
            key => new Regex(key.Pattern, key.CaseInsensitive ? IcuRegex.Options : RegexOptions.CultureInvariant));

    /// <summary>Every match of <paramref name="pattern"/> in <paramref name="text"/> replaced by <paramref name="template"/> ("$1" names a group).</summary>
    public static string Replace(string text, string pattern, string template, bool caseInsensitive = false) =>
        Get(pattern, caseInsensitive).Replace(text, template);

    public static bool Contains(string text, string pattern, bool caseInsensitive = false) =>
        Get(pattern, caseInsensitive).IsMatch(text);
}
