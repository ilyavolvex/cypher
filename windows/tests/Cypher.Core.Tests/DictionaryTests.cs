// Ported from dictation-own/Tests/DictationCoreTests/DictionaryTests.swift, case for case.
// Test list, written before the code (Mac):
// - a heard phrase is replaced by its written form
// - matching ignores case
// - matching is whole word only ("ai" must not touch "said")
// - multi-word heard phrases work and tolerate extra spaces between words
// - the written form itself is normalised to its own spelling ("macos" -> "macOS")
// - longer phrases win over shorter ones that overlap
// - punctuation next to a word does not block a match
// - regex characters in entries are treated literally
// - blank entries are ignored
// - text without matches comes back unchanged

namespace Cypher.Core.Tests;

public class DictionaryTests
{
    private static DictionaryEntry Entry(string written, string heard = "") => new(written, heard);

    [Fact]
    public void ReplacesHeardPhrase() =>
        Assert.Equal("I work at Acme Labs", Replacements.Apply("I work at acme", [Entry("Acme Labs", heard: "acme")]));

    [Fact]
    public void IgnoresCase() =>
        Assert.Equal("Parakeet TDT is fast", Replacements.Apply("Parakeet Tea Dee Tee is fast", [Entry("Parakeet TDT", heard: "parakeet tea dee tee")]));

    [Fact]
    public void WholeWordOnly() =>
        Assert.Equal("She said AI is fine", Replacements.Apply("She said ai is fine", [Entry("AI", heard: "ai")]));

    [Fact]
    public void MultiWordToleratesExtraSpaces() =>
        Assert.Equal("open Claude Code now", Replacements.Apply("open claude   code now", [Entry("Claude Code", heard: "claude code")]));

    [Fact]
    public void NormalisesWrittenFormItself() =>
        Assert.Equal("Update macOS today", Replacements.Apply("Update MacOS today", [Entry("macOS")]));

    [Fact]
    public void LongerPhraseWins()
    {
        DictionaryEntry[] entries = [Entry("Maria", heard: "maria"), Entry("Maria Lindqvist", heard: "maria lindquist")];
        Assert.Equal("call Maria Lindqvist and Maria", Replacements.Apply("call maria lindquist and maria", entries));
    }

    [Fact]
    public void PunctuationDoesNotBlock() =>
        Assert.Equal("Hello, Johan.", Replacements.Apply("Hello, yohan.", [Entry("Johan", heard: "yohan")]));

    [Fact]
    public void RegexCharactersAreLiteral()
    {
        Assert.Equal("C++ and c", Replacements.Apply("c plus plus and c", [Entry("C++", heard: "c plus plus"), Entry("$1 (x)", heard: "dollar")]));
        Assert.Equal("a $1 (x) b", Replacements.Apply("a dollar b", [Entry("$1 (x)", heard: "dollar")]));
    }

    [Fact]
    public void BlankEntriesIgnored() =>
        Assert.Equal("nothing here", Replacements.Apply("nothing here", [Entry("  ", heard: "nothing"), Entry("", heard: "")]));

    [Fact]
    public void UnchangedWithoutMatches()
    {
        Assert.Equal("plain text", Replacements.Apply("plain text", [Entry("Acme", heard: "akme")]));
        Assert.Equal("plain text", Replacements.Apply("plain text", []));
    }
}
