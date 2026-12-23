// Test list, written before the code:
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

import Testing
@testable import DictationCore

struct DictionaryTests {
    private func entry(_ written: String, heard: String = "") -> DictionaryEntry {
        DictionaryEntry(written: written, heard: heard)
    }

    @Test func replacesHeardPhrase() {
        let out = Replacements.apply(to: "I work at acme", entries: [entry("Acme Labs", heard: "acme")])
        #expect(out == "I work at Acme Labs")
    }

    @Test func ignoresCase() {
        let out = Replacements.apply(to: "Parakeet Tea Dee Tee is fast", entries: [entry("Parakeet TDT", heard: "parakeet tea dee tee")])
        #expect(out == "Parakeet TDT is fast")
    }

    @Test func wholeWordOnly() {
        let out = Replacements.apply(to: "She said ai is fine", entries: [entry("AI", heard: "ai")])
        #expect(out == "She said AI is fine")
    }

    @Test func multiWordToleratesExtraSpaces() {
        let out = Replacements.apply(to: "open claude   code now", entries: [entry("Claude Code", heard: "claude code")])
        #expect(out == "open Claude Code now")
    }

    @Test func normalisesWrittenFormItself() {
        let out = Replacements.apply(to: "Update MacOS today", entries: [entry("macOS")])
        #expect(out == "Update macOS today")
    }

    @Test func longerPhraseWins() {
        let entries = [entry("Maria", heard: "maria"), entry("Maria Lindqvist", heard: "maria lindquist")]
        let out = Replacements.apply(to: "call maria lindquist and maria", entries: entries)
        #expect(out == "call Maria Lindqvist and Maria")
    }

    @Test func punctuationDoesNotBlock() {
        let out = Replacements.apply(to: "Hello, yohan.", entries: [entry("Johan", heard: "yohan")])
        #expect(out == "Hello, Johan.")
    }

    @Test func regexCharactersAreLiteral() {
        let out = Replacements.apply(to: "c plus plus and c", entries: [entry("C++", heard: "c plus plus"), entry("$1 (x)", heard: "dollar")])
        #expect(out == "C++ and c")
        #expect(Replacements.apply(to: "a dollar b", entries: [entry("$1 (x)", heard: "dollar")]) == "a $1 (x) b")
    }

    @Test func blankEntriesIgnored() {
        let out = Replacements.apply(to: "nothing here", entries: [entry("  ", heard: "nothing"), entry("", heard: "")])
        #expect(out == "nothing here")
    }

    @Test func heardAliasesSplitTrimAndDeduplicate() {
        #expect(entry("Claude Code", heard: "cloud code, clot quote ,clot cot").heardAliases == ["cloud code", "clot quote", "clot cot"])
        #expect(entry("X", heard: " a ,, ,A, b ").heardAliases == ["a", "b"])
        #expect(entry("X", heard: "").heardAliases == [])
        #expect(entry("X", heard: " , ").heardAliases == [])
    }

    @Test func everyAliasIsReplaced() {
        let entries = [entry("Claude Code", heard: "cloud code, clot quote, clot cot")]
        #expect(Replacements.apply(to: "I use cloud code and clot quote and clot cot and claude code",
                                   entries: entries) == "I use Claude Code and Claude Code and Claude Code and Claude Code")
    }

    @Test func addingAliases() {
        let base = entry("Claude Code", heard: "cloud code")
        let merged = base.addingAliases("clot quote, Cloud Code, clot cot")
        #expect(merged?.heard == "cloud code, clot quote, clot cot")
        #expect(merged?.id == base.id)
        #expect(merged?.written == "Claude Code")
        #expect(base.addingAliases("CLOUD CODE") == nil)
        #expect(base.addingAliases("  ") == nil)
        #expect(entry("Claude Code").addingAliases("cloud code")?.heard == "cloud code")
    }

    @Test func changedEntriesReplaceTheCachedPattern() {
        let a = [entry("Acme Labs", heard: "acme")], b = [entry("Johan", heard: "yohan")]
        #expect(Replacements.apply(to: "acme and yohan", entries: a) == "Acme Labs and yohan")
        #expect(Replacements.apply(to: "acme and yohan", entries: b) == "acme and Johan")
        #expect(Replacements.apply(to: "acme and yohan", entries: a) == "Acme Labs and yohan")
    }

    @Test func unchangedWithoutMatches() {
        #expect(Replacements.apply(to: "plain text", entries: [entry("Acme", heard: "akme")]) == "plain text")
        #expect(Replacements.apply(to: "plain text", entries: []) == "plain text")
    }
}
