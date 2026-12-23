// Test list, written before the code:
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

import Testing
@testable import DictationCore

struct TextTidyTests {
    static let en: [DictationLanguage] = [.english]

    @Test func cleanTextUnchanged() {
        let s = "Hello there. How are you? I'm fine, thanks!"
        #expect(TextTidy.apply(s) == s)
    }

    static let normalizeCases: [(String, String)] = [
        ("  Hello   world \t again ", " Hello world again "),
        ("Hello \n world", "Hello\nworld"),
        ("One\n\n\n\nTwo", "One\n\nTwo"),
        ("( hello )", "(hello)"),
        ("[ x ] { y }", "[x] {y}"),
        ("\u{201C} quoted\u{201D}", "\u{201C}quoted\u{201D}"),
        ("yes , really .", "yes, really."),
        ("Wait ; what ?", "Wait; what?"),
        ("a,, b", "a, b"),
        ("end,.", "end."),
        ("end.,", "end."),
        ("Done., next", "Done. next"),
        ("I'll call at 9 a.m., then lunch.", "I'll call at 9 a.m., then lunch."),
        ("Made in the U.S., and sold.", "Made in the U.S., and sold."),
        ("e.g., this", "e.g., this"),
        ("Fruit etc., and more", "Fruit etc., and more"),
        ("и т.д., и всё", "и т.д., и всё"),
        ("Wait..., what", "Wait..., what"),
        ("end..", "end."),
        ("end.. Next", "end. Next"),
        ("Wait... what", "Wait... what"),
        ("Really?!", "Really?!"),
        ("Really!?", "Really!?"),
        ("Hello,world", "Hello, world"),
        ("Really?Yes", "Really? Yes"),
        ("Stop!Now", "Stop! Now"),
        ("one;two", "one; two"),
        ("3,500", "3,500"),
        ("v1.2", "v1.2"),
        ("github.com", "github.com"),
        ("a/b", "a/b"),
        ("cd ../src", "cd ../src"),
        ("https://x.com/search?q=test", "https://x.com/search?q=test"),
        ("...", "..."),
        ("?!", "?!"),
    ]

    @Test(arguments: normalizeCases)
    func normalize(_ input: String, _ expected: String) {
        #expect(TextTidy.normalizeSpacingAndPunctuation(input) == expected)
    }

    static let applyCases: [(String, String)] = [
        ("  Hello   world \n again ", "Hello world\nAgain"),
        ("Yes , really .", "Yes, really."),
        ("first. second? third! fourth", "First. Second? Third! Fourth"),
        ("line one\nline two", "Line one\nLine two"),
        ("\n", "\n"),
        ("\n\n", "\n\n"),
        ("Bring tools, e.g. a hammer.", "Bring tools, e.g. a hammer."),
        ("See fig. two.", "See fig. Two."),
        ("See fig. 3 here.", "See fig. 3 here."),
        ("The answer is no. we should go.", "The answer is no. We should go."),
        ("See no. 5 on the list.", "See no. 5 on the list."),
        ("Read vol. 2 first.", "Read vol. 2 first."),
        ("Done., next", "Done. Next"),
        ("Ask prof. smith.", "Ask prof. smith."),
        ("Яблоки, груши и т.д. и всё.", "Яблоки, груши и т.д. и всё."),
        ("macOS is here. iPhone too. eBay also.", "macOS is here. iPhone too. eBay also."),
        ("Done.\nmacOS next", "Done.\nmacOS next"),
    ]

    @Test(arguments: applyCases)
    func apply(_ input: String, _ expected: String) {
        #expect(TextTidy.apply(input) == expected)
    }

    /// Every abbreviation keeps the next word in its sentence.
    @Test(arguments: TextTidy.abbreviations.subtracting(TextTidy.numberAbbreviations).sorted())
    func abbreviationDoesNotEndTheSentence(_ abbreviation: String) {
        let text = "Word \(abbreviation). next"
        #expect(TextTidy.apply(text) == text)
    }

    @Test func dictionarySpellingKeepsItsFirstLetter() {
        #expect(TextTidy.apply("ffmpeg is fast. ffmpeg again.", keepCapitals: ["ffmpeg"]) == "ffmpeg is fast. ffmpeg again.")
        #expect(TextTidy.apply("ffmpeg is fast.") == "Ffmpeg is fast.")
    }

    static let iCases: [(String, [DictationLanguage], String)] = [
        ("so i think i'm right", en, "So I think I'm right"),
        ("i've seen it, i'll go, i'd say", en, "I've seen it, I'll go, I'd say"),
        ("and then i", en, "And then I"),
        ("the x.i field", en, "The x.i field"),
        ("i.e. this", en, "I.e. this"),
        ("pi is big", en, "Pi is big"),
        ("he said \"i\" once", en, "He said \"i\" once"),
        ("open /usr/i now", en, "Open /usr/i now"),
        ("He wrote \"so i think\" there", en, "He wrote \"so i think\" there"),
        ("He wrote \u{201C}so i think\u{201D} and i agree", en, "He wrote \u{201C}so i think\u{201D} and I agree"),
        ("Он написал \u{00AB}so i think\u{00BB}", en, "Он написал \u{00AB}so i think\u{00BB}"),
        ("so i think", [], "So i think"),
        ("so i think", [.russian], "So i think"),
        ("kot i pies", [.english, .polish], "Kot i pies"),
        ("so i think", [.english, .german], "So I think"),
    ]

    @Test(arguments: iCases)
    func standaloneI(_ input: String, _ languages: [DictationLanguage], _ expected: String) {
        #expect(TextTidy.apply(input, languages: languages) == expected)
    }

    @Test func wordsPreserved() {
        let input = "um so we ship it on tuesday. ok"
        let words = { (s: String) in s.lowercased().split(separator: " ").map { $0.trimmingCharacters(in: .punctuationCharacters) } }
        #expect(words(TextTidy.apply(input)) == words(input))
    }
}
