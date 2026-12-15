// Ported from dictation-own/Tests/DictationCoreTests/TextTidyTests.swift, case for case.
// Test list, written before the code (Mac):
// - engine output that is already clean passes through unchanged
// - runs of spaces and newlines collapse to one space, ends are trimmed
// - a space before a comma or full stop is removed
// - the first letter and the first letter after . ? ! are capitalised
// - abbreviations like "e.g." do not start a new sentence
// - words are never added, removed or reordered

using System.Globalization;

namespace Cypher.Core.Tests;

public class TextTidyTests
{
    [Fact]
    public void CleanTextUnchanged()
    {
        const string s = "Hello there. How are you? I'm fine, thanks!";
        Assert.Equal(s, TextTidy.Apply(s));
    }

    [Fact]
    public void Spacing()
    {
        Assert.Equal("Hello world again", TextTidy.Apply("  Hello   world \n again "));
        Assert.Equal("Yes, really.", TextTidy.Apply("Yes , really ."));
    }

    [Fact]
    public void SentenceCapitals() => Assert.Equal("First. Second? Third! Fourth", TextTidy.Apply("first. second? third! fourth"));

    [Fact]
    public void Abbreviations() => Assert.Equal("Bring tools, e.g. a hammer.", TextTidy.Apply("Bring tools, e.g. a hammer."));

    [Fact]
    public void WordsPreserved()
    {
        const string input = "um so we ship it on tuesday. ok";
        // Foundation's trimmingCharacters(in: .punctuationCharacters): category P at both ends.
        static List<string> Words(string s) => s.ToLowerInvariant().Split(' ', StringSplitOptions.RemoveEmptyEntries)
            .Select(w => w.Trim(w.Where(c => char.GetUnicodeCategory(c) is >= UnicodeCategory.ConnectorPunctuation and <= UnicodeCategory.OtherPunctuation).Distinct().ToArray()))
            .ToList();
        Assert.Equal(Words(input), Words(TextTidy.Apply(input)));
    }
}
