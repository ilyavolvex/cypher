// Test list, written before the code:
// Choosing the language
// - English speech: the Latin decode is confident and real words, the Cyrillic one is not: English
// - Russian speech: the Cyrillic decode wins even though the Latin decode gets the Latin head start
// - accented English that the model writes as Cyrillic look-alike words: the Latin head start
//   (measured on the corpus) still picks English when the Cyrillic text is not real Russian
// - a missing dictionary for one language leaves real words out for every candidate, so one
//   missing dictionary cannot tilt the choice
// - one candidate only (one alphabet selected): that one, no tie break
// - no candidates with words (silence): the first selected language
// Short takes
// - a short take with a clear score keeps the score's choice, whatever came before
// - a short take with close scores stays with the previous dictation's language if it was within
//   five minutes
// - the same take with the previous dictation older than five minutes takes the first selected language
// - a long take with close scores is decided by the score, not by the tie break
// - the previous language maps to its alphabet's candidate (Ukrainian before counts for the Cyrillic decode)
// Evidence helpers
// - real word share counts letter words only and ignores digits and punctuation
// - mean log confidence of no tokens is very low, not a crash
// - script check: Latin text with digits passes Latin and fails Cyrillic; Cyrillic text with
//   digits passes Cyrillic; ASCII letters fail Cyrillic; "€" passes both
// - output text for a Cyrillic winner keeps the unhinted decode when it is mostly Cyrillic (English
//   terms like "iPhone" stay in Latin), and uses the hinted decode when the unhinted one is mostly Latin
// - output text for a Latin winner is always the hinted Latin decode
// Selection
// - first selection: English, the old single choice, and supported preferred and keyboard languages
// - an existing selection is kept as is (order normalised), unknown codes dropped
// - "auto" from the old setting adds nothing
// - one decode per alphabet: English and German share one Latin decode; English and Russian get two
// - languages sharing an alphabet are reported as indistinguishable

import Foundation
import Testing
@testable import DictationCore

struct LanguageChoiceTests {
    typealias C = LanguageChoice.Candidate
    let now = Date(timeIntervalSince1970: 1_000_000)
    let enRu: [DictationLanguage] = [.english, .russian]

    func en(_ log: Double, _ words: Double?, count: Int = 8) -> C { C(language: .english, meanLogConfidence: log, realWordShare: words, wordCount: count) }
    func ru(_ log: Double, _ words: Double?, count: Int = 8) -> C { C(language: .russian, meanLogConfidence: log, realWordShare: words, wordCount: count) }

    // Values below are taken from corpus rows (rounded).
    @Test func englishSpeech() {
        let d = LanguageChoice.choose([en(-0.05, 1.0), ru(-1.3, 0.78)], selection: enRu, previous: nil, now: now)
        #expect(d.language == .english)
        #expect(d.reason == .score)
    }

    @Test func russianSpeech() {
        let d = LanguageChoice.choose([en(-1.6, 0.4), ru(-0.1, 1.0)], selection: enRu, previous: nil, now: now)
        #expect(d.language == .russian)
    }

    @Test func accentedEnglishWrittenAsCyrillic() {
        // Lesya, "The new build is running...": the model favoured Cyrillic, yet the Cyrillic text
        // is not Russian ("Сенобилдайс раненын ...").
        let d = LanguageChoice.choose([en(-0.9, 0.62), ru(-0.42, 0.30)], selection: enRu, previous: nil, now: now)
        #expect(d.language == .english)
    }

    @Test func missingDictionaryIsNeutral() {
        // Real-word share would favour Russian; without the English dictionary it must not count at all.
        let withBoth = LanguageChoice.choose([en(-0.5, 0.2), ru(-0.3, 1.0)], selection: enRu, previous: nil, now: now)
        let missing = LanguageChoice.choose([en(-0.5, nil), ru(-0.3, 1.0)], selection: enRu, previous: nil, now: now)
        #expect(withBoth.language == .russian)
        #expect(missing.language == .english)
        #expect(missing.scores.allSatisfy { $0.realWords == nil })
    }

    @Test func singleCandidate() {
        let d = LanguageChoice.choose([ru(-2, 0, count: 1)], selection: [.russian], previous: (.english, now), now: now)
        #expect(d.language == .russian)
        #expect(d.reason == .score)
    }

    @Test func silenceTakesFirstSelected() {
        let d = LanguageChoice.choose([en(-9, nil, count: 0), ru(-9, nil, count: 0)], selection: [.russian, .english], previous: nil, now: now)
        #expect(d.language == .english, "picker order puts English first")
    }

    @Test func clearShortTakeIgnoresPrevious() {
        // "Да": Cyrillic decode clearly better.
        let d = LanguageChoice.choose([en(-3.2, 0, count: 1), ru(-0.05, 1, count: 1)], selection: enRu, previous: (.english, now - 10), now: now)
        #expect(d.language == .russian)
        #expect(d.reason == .score)
    }

    /// Scores within the margin: "Не сейчас" by a non-native voice scored this close.
    func closeShort() -> [C] { [en(-1.0, 0.5, count: 2), ru(-0.05, 0.5, count: 2)] }

    @Test func closeShortTakeFollowsRecentPrevious() {
        let d = LanguageChoice.choose(closeShort(), selection: enRu, previous: (.russian, now - 120), now: now)
        #expect(d.language == .russian)
        #expect(d.reason == .previous)
        let e = LanguageChoice.choose(closeShort(), selection: enRu, previous: (.english, now - 120), now: now)
        #expect(e.language == .english)
    }

    @Test func closeShortTakeWithOldPreviousTakesFirstSelected() {
        let d = LanguageChoice.choose(closeShort(), selection: enRu, previous: (.russian, now - 600), now: now)
        #expect(d.language == .english)
        #expect(d.reason == .firstSelected)
        let none = LanguageChoice.choose(closeShort(), selection: enRu, previous: nil, now: now)
        #expect(none.reason == .firstSelected)
    }

    @Test func closeLongTakeUsesScore() {
        let d = LanguageChoice.choose([en(-1.0, 0.5, count: 6), ru(-0.05, 0.5, count: 6)], selection: enRu, previous: (.english, now - 10), now: now)
        #expect(d.reason == .score)
        #expect(d.language == .russian)
    }

    @Test func previousMapsToItsAlphabet() {
        let d = LanguageChoice.choose(closeShort(), selection: [.english, .russian, .ukrainian], previous: (.ukrainian, now - 30), now: now)
        #expect(d.language == .russian, "the Cyrillic candidate stands for every Cyrillic language")
        #expect(d.reason == .previous)
    }

    @Test func realWordShare() {
        let share = LanguageChoice.realWordShare("Купи iPhone 16, ok?") { ["Купи", "ok"].contains($0) }
        #expect(share == 2.0 / 3.0)
        #expect(LanguageChoice.realWordShare("16, 17.") { _ in true } == nil)
        #expect(LanguageChoice.words(in: "e-mail, it's 25") == ["e", "mail", "it", "s"])
    }

    @Test func meanLogConfidence() {
        #expect(LanguageChoice.meanLogConfidence([]) < -5)
        #expect(abs(LanguageChoice.meanLogConfidence([1, 1]) - 0) < 1e-9)
        #expect(LanguageChoice.meanLogConfidence([0]).isFinite)
    }

    @Test func scriptCheck() {
        #expect(DictationLanguage.Script.latin.allows("Send it at 17:00, okay?"))
        #expect(!DictationLanguage.Script.cyrillic.allows("Send it"))
        #expect(DictationLanguage.Script.cyrillic.allows("Скинь в 17:00, ладно?"))
        #expect(!DictationLanguage.Script.latin.allows("Скинь"))
        #expect(DictationLanguage.Script.latin.allows("12 €") && DictationLanguage.Script.cyrillic.allows("12 €"))
        #expect(DictationLanguage.Script.greek.allows("Καλημέρα"))
    }

    @Test func cyrillicWinnerKeepsLatinTerms() {
        let unhinted = "Купи iPhone 16 Pro, он стоит 1200 евро."
        let hinted = "Купи айфон 16 Про, он стоит 1200 евро."
        #expect(LanguageChoice.outputText(winner: .russian, hinted: hinted, unhinted: unhinted) == unhinted)
        // Mostly Latin: the unhinted decode drifted, so the Cyrillic decode is the one to use.
        #expect(LanguageChoice.outputText(winner: .russian, hinted: "Так окей давай", unhinted: "Tak, okay, dabei") == "Так окей давай")
        #expect(LanguageChoice.outputText(winner: .russian, hinted: "Да.", unhinted: nil) == "Да.")
    }

    @Test func latinWinnerUsesHinted() {
        #expect(LanguageChoice.outputText(winner: .english, hinted: "Damn, cypher", unhinted: "Дэм, сайфер") == "Damn, cypher")
        #expect(LanguageChoice.outputText(winner: .english, hinted: "Send it.", unhinted: "Send it.") == "Send it.")
    }
}

struct LanguageSelectionTests {
    @Test func firstSelection() {
        #expect(LanguageSelection.load(stored: nil, legacy: nil, preferred: ["en-FI", "ru-FI"], keyboards: []) == [.english, .russian])
        #expect(LanguageSelection.load(stored: nil, legacy: "en", preferred: ["en-FI"], keyboards: ["ru", "en"]) == [.english, .russian])
        #expect(LanguageSelection.load(stored: nil, legacy: "de", preferred: ["ja-JP"], keyboards: []) == [.english, .german])
        #expect(LanguageSelection.load(stored: nil, legacy: nil, preferred: ["zh-Hans"], keyboards: []) == [.english])
    }

    @Test func autoAddsNothing() {
        #expect(LanguageSelection.load(stored: nil, legacy: "auto", preferred: [], keyboards: []) == [.english])
    }

    @Test func storedSelectionKept() {
        #expect(LanguageSelection.load(stored: ["ru"], legacy: "en", preferred: ["en-US"], keyboards: []) == [.russian])
        #expect(LanguageSelection.load(stored: ["ru", "xx", "en"], legacy: nil, preferred: [], keyboards: []) == [.english, .russian])
        // Only unknown codes stored: treated as no selection.
        #expect(LanguageSelection.load(stored: ["xx"], legacy: nil, preferred: [], keyboards: []) == [.english])
    }

    @Test func oneDecodePerAlphabet() {
        #expect(LanguageSelection.decodes(for: [.english, .german]) == [.english])
        #expect(LanguageSelection.decodes(for: [.russian, .english]) == [.english, .russian])
        #expect(LanguageSelection.decodes(for: [.german, .ukrainian, .russian]) == [.german, .russian])
    }

    @Test func indistinguishable() {
        #expect(LanguageSelection.indistinguishable(in: [.english, .russian]).isEmpty)
        #expect(LanguageSelection.indistinguishable(in: [.english, .german, .russian]) == [[.english, .german]])
    }

    @Test func localeCodes() {
        #expect(DictationLanguage(locale: "ru-FI") == .russian)
        #expect(DictationLanguage(locale: "en_GB") == .english)
        #expect(DictationLanguage(locale: "pt-BR") == .portuguese)
        #expect(DictationLanguage(locale: "ja") == nil)
    }
}
