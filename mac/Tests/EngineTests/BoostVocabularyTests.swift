// Test list, written before the code. Pure checks on the word boosting terms, no model loaded:
// - every comma separated "Heard as" alias of an entry becomes an alias of its term
// - a change in the aliases alone makes the vocabulary different, so setBoostedWords rebuilds
// - the same dictionary gives the same vocabulary, so nothing is rebuilt

import DictationCore
import Testing
@testable import DictationEngine

struct BoostVocabularyTests {
    @Test func aliasesComeFromHeardAs() {
        let terms = Transcriber.vocabulary(for: [DictionaryEntry(written: "Claude Code", heard: "cloud code, clot quote"),
                                                 DictionaryEntry(written: "AI", heard: "ai")])
        #expect(terms.map(\.text) == ["Claude Code"])
        #expect(terms.first?.aliases == ["cloud code", "clot quote"])
    }

    @Test func aliasChangeAloneRebuilds() {
        let before = Transcriber.vocabulary(for: [DictionaryEntry(written: "Claude Code", heard: "cloud code")])
        let after = Transcriber.vocabulary(for: [DictionaryEntry(written: "Claude Code", heard: "cloud code, clot quote")])
        let same = Transcriber.vocabulary(for: [DictionaryEntry(written: "Claude Code", heard: "cloud code")])
        #expect(!Transcriber.sameVocabulary(before, after))
        #expect(Transcriber.sameVocabulary(before, same))
    }
}
