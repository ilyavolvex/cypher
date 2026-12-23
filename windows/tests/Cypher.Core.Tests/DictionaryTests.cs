// Ported from mac/Tests/DictationCoreTests/DictionaryTests.swift, case for case.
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
// - "Heard as" holds several aliases separated by commas: each is replaced, pieces are trimmed,
//   empty pieces dropped, repeats (ignoring case) dropped
// - adding aliases to an entry appends only new ones and keeps id and written; nothing new is nil
// - the compiled pattern is kept for one dictionary at a time: changed entries take effect at once,
//   and going back to earlier entries works too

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
    public void HeardAliasesSplitTrimAndDeduplicate()
    {
        Assert.Equal(["cloud code", "clot quote", "clot cot"], Entry("Claude Code", heard: "cloud code, clot quote ,clot cot").HeardAliases());
        Assert.Equal(["a", "b"], Entry("X", heard: " a ,, ,A, b ").HeardAliases());
        Assert.Equal([], Entry("X", heard: "").HeardAliases());
        Assert.Equal([], Entry("X", heard: " , ").HeardAliases());
    }

    [Fact]
    public void EveryAliasIsReplaced()
    {
        DictionaryEntry[] entries = [Entry("Claude Code", heard: "cloud code, clot quote, clot cot")];
        Assert.Equal("I use Claude Code and Claude Code and Claude Code and Claude Code",
                     Replacements.Apply("I use cloud code and clot quote and clot cot and claude code", entries));
    }

    [Fact]
    public void AddingAliases()
    {
        var baseEntry = Entry("Claude Code", heard: "cloud code");
        var merged = baseEntry.AddingAliases("clot quote, Cloud Code, clot cot");
        Assert.Equal("cloud code, clot quote, clot cot", merged?.Heard);
        Assert.Equal(baseEntry.Id, merged?.Id);
        Assert.Equal("Claude Code", merged?.Written);
        Assert.Null(baseEntry.AddingAliases("CLOUD CODE"));
        Assert.Null(baseEntry.AddingAliases("  "));
        Assert.Equal("cloud code", Entry("Claude Code").AddingAliases("cloud code")?.Heard);
    }

    [Fact]
    public void ChangedEntriesReplaceTheCachedPattern()
    {
        DictionaryEntry[] a = [Entry("Acme Labs", heard: "acme")], b = [Entry("Johan", heard: "yohan")];
        Assert.Equal("Acme Labs and yohan", Replacements.Apply("acme and yohan", a));
        Assert.Equal("acme and Johan", Replacements.Apply("acme and yohan", b));
        Assert.Equal("Acme Labs and yohan", Replacements.Apply("acme and yohan", a));
    }

    [Fact]
    public void UnchangedWithoutMatches()
    {
        Assert.Equal("plain text", Replacements.Apply("plain text", [Entry("Acme", heard: "akme")]));
        Assert.Equal("plain text", Replacements.Apply("plain text", []));
    }
}
