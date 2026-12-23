// Ported from mac/Tests/DictationCoreTests/TextTidyTests.swift, case for case.
// Test list, written before the code (Mac):
// - engine output that is already clean passes through unchanged
// - runs of spaces and tabs collapse to one space, ends are trimmed; line breaks are kept, the
//   spaces around them go, three or more become two, a break at either end stays
// - no space before closing marks or after opening brackets
// - doubled marks reduced (",," ",." ".," ".."), while "...", "?!" and "!?" stay
// - a letter glued to "," "?" "!" ";" gets its space; digits, decimals, URLs and paths do not
// - the first letter and the first letter after . ? ! and a line break are capitalised
// - abbreviations ("e.g.", "fig.", "т.д.") do not start a new sentence
// - words with an inner capital ("macOS", "iPhone", "eBay") and dictionary spellings keep their
//   first letter at a sentence start
// - the standalone English "i" (and "i'm", "i've", "i'll", "i'd") is capitalised when English is
//   a candidate, never inside words, paths or quotes, never with a language where "i" is a word
// - words are never added, removed or reordered

using System.Globalization;
using static Cypher.Core.DictationLanguage;

namespace Cypher.Core.Tests;

public class TextTidyTests
{
    private static readonly DictationLanguage[] En = [English];

    [Fact]
    public void CleanTextUnchanged()
    {
        const string s = "Hello there. How are you? I'm fine, thanks!";
        Assert.Equal(s, TextTidy.Apply(s));
    }

    public static TheoryData<string, string> NormalizeCases => new()
    {
        { "  Hello   world \t again ", " Hello world again " },
        { "Hello \n world", "Hello\nworld" },
        { "One\n\n\n\nTwo", "One\n\nTwo" },
        { "( hello )", "(hello)" },
        { "[ x ] { y }", "[x] {y}" },
        { "\u201C quoted\u201D", "\u201Cquoted\u201D" },
        { "yes , really .", "yes, really." },
        { "Wait ; what ?", "Wait; what?" },
        { "a,, b", "a, b" },
        { "end,.", "end." },
        { "end.,", "end." },
        { "Done., next", "Done. next" },
        { "I'll call at 9 a.m., then lunch.", "I'll call at 9 a.m., then lunch." },
        { "Made in the U.S., and sold.", "Made in the U.S., and sold." },
        { "e.g., this", "e.g., this" },
        { "Fruit etc., and more", "Fruit etc., and more" },
        { "и т.д., и всё", "и т.д., и всё" },
        { "Wait..., what", "Wait..., what" },
        { "end..", "end." },
        { "end.. Next", "end. Next" },
        { "Wait... what", "Wait... what" },
        { "Really?!", "Really?!" },
        { "Really!?", "Really!?" },
        { "Hello,world", "Hello, world" },
        { "Really?Yes", "Really? Yes" },
        { "Stop!Now", "Stop! Now" },
        { "one;two", "one; two" },
        { "3,500", "3,500" },
        { "v1.2", "v1.2" },
        { "github.com", "github.com" },
        { "a/b", "a/b" },
        { "cd ../src", "cd ../src" },
        { "https://x.com/search?q=test", "https://x.com/search?q=test" },
        { "...", "..." },
        { "?!", "?!" },
    };

    [Theory, MemberData(nameof(NormalizeCases))]
    public void Normalize(string input, string expected) =>
        Assert.Equal(expected, TextTidy.NormalizeSpacingAndPunctuation(input));

    public static TheoryData<string, string> ApplyCases => new()
    {
        { "  Hello   world \n again ", "Hello world\nAgain" },
        { "Yes , really .", "Yes, really." },
        { "first. second? third! fourth", "First. Second? Third! Fourth" },
        { "line one\nline two", "Line one\nLine two" },
        { "\n", "\n" },
        { "\n\n", "\n\n" },
        { "Bring tools, e.g. a hammer.", "Bring tools, e.g. a hammer." },
        { "See fig. two.", "See fig. Two." },
        { "See fig. 3 here.", "See fig. 3 here." },
        { "The answer is no. we should go.", "The answer is no. We should go." },
        { "See no. 5 on the list.", "See no. 5 on the list." },
        { "Read vol. 2 first.", "Read vol. 2 first." },
        { "Done., next", "Done. Next" },
        { "Ask prof. smith.", "Ask prof. smith." },
        { "Яблоки, груши и т.д. и всё.", "Яблоки, груши и т.д. и всё." },
        { "macOS is here. iPhone too. eBay also.", "macOS is here. iPhone too. eBay also." },
        { "Done.\nmacOS next", "Done.\nmacOS next" },
    };

    [Theory, MemberData(nameof(ApplyCases))]
    public void Apply(string input, string expected) => Assert.Equal(expected, TextTidy.Apply(input));

    public static TheoryData<string> Abbreviations => new(TextTidy.Abbreviations.Except(TextTidy.NumberAbbreviations).Order(StringComparer.Ordinal));

    /// <summary>Every abbreviation keeps the next word in its sentence.</summary>
    [Theory, MemberData(nameof(Abbreviations))]
    public void AbbreviationDoesNotEndTheSentence(string abbreviation)
    {
        var text = $"Word {abbreviation}. next";
        Assert.Equal(text, TextTidy.Apply(text));
    }

    [Fact]
    public void DictionarySpellingKeepsItsFirstLetter()
    {
        Assert.Equal("ffmpeg is fast. ffmpeg again.", TextTidy.Apply("ffmpeg is fast. ffmpeg again.", keepCapitals: ["ffmpeg"]));
        Assert.Equal("Ffmpeg is fast.", TextTidy.Apply("ffmpeg is fast."));
    }

    public static TheoryData<string, DictationLanguage[], string> ICases => new()
    {
        { "so i think i'm right", En, "So I think I'm right" },
        { "i've seen it, i'll go, i'd say", En, "I've seen it, I'll go, I'd say" },
        { "and then i", En, "And then I" },
        { "the x.i field", En, "The x.i field" },
        { "i.e. this", En, "I.e. this" },
        { "pi is big", En, "Pi is big" },
        { "he said \"i\" once", En, "He said \"i\" once" },
        { "open /usr/i now", En, "Open /usr/i now" },
        { "He wrote \"so i think\" there", En, "He wrote \"so i think\" there" },
        { "He wrote \u201Cso i think\u201D and i agree", En, "He wrote \u201Cso i think\u201D and I agree" },
        { "Он написал \u00ABso i think\u00BB", En, "Он написал \u00ABso i think\u00BB" },
        { "so i think", [], "So i think" },
        { "so i think", [Russian], "So i think" },
        { "kot i pies", [English, Polish], "Kot i pies" },
        { "so i think", [English, German], "So I think" },
    };

    [Theory, MemberData(nameof(ICases))]
    public void StandaloneI(string input, DictationLanguage[] languages, string expected) =>
        Assert.Equal(expected, TextTidy.Apply(input, languages));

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
