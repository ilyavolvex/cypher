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

    @Test func unchangedWithoutMatches() {
        #expect(Replacements.apply(to: "plain text", entries: [entry("Acme", heard: "akme")]) == "plain text")
        #expect(Replacements.apply(to: "plain text", entries: []) == "plain text")
    }
}
