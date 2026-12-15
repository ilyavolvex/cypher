// Test list, written before the code:
// - engine output that is already clean passes through unchanged
// - runs of spaces and newlines collapse to one space, ends are trimmed
// - a space before a comma or full stop is removed
// - the first letter and the first letter after . ? ! are capitalised
// - abbreviations like "e.g." do not start a new sentence
// - words are never added, removed or reordered

import Testing
@testable import DictationCore

struct TextTidyTests {
    @Test func cleanTextUnchanged() {
        let s = "Hello there. How are you? I'm fine, thanks!"
        #expect(TextTidy.apply(s) == s)
    }

    @Test func spacing() {
        #expect(TextTidy.apply("  Hello   world \n again ") == "Hello world again")
        #expect(TextTidy.apply("Yes , really .") == "Yes, really.")
    }

    @Test func sentenceCapitals() {
        #expect(TextTidy.apply("first. second? third! fourth") == "First. Second? Third! Fourth")
    }

    @Test func abbreviations() {
        #expect(TextTidy.apply("Bring tools, e.g. a hammer.") == "Bring tools, e.g. a hammer.")
    }

    @Test func wordsPreserved() {
        let input = "um so we ship it on tuesday. ok"
        let words = { (s: String) in s.lowercased().split(separator: " ").map { $0.trimmingCharacters(in: .punctuationCharacters) } }
        #expect(words(TextTidy.apply(input)) == words(input))
    }
}
