// Test list, written before the code. One table of input, the languages the take may be in, and
// expected output covering:
// - one word repeated, with and without a comma, two and three or more times, English and Russian
// - two- and three-word phrases repeated, with and without a comma, English and Russian
// - punctuation after the last copy stays ("I must, I must." -> "I must.")
// - the first copy's casing wins: a capitalised sentence start, a dictionary spelling ("iPhone")
// - never across a sentence or line boundary: . ? ! : ; and a line break block
// - never tokens with digits ("5 5", "20 20")
// - never inside quotation marks: straight, curly, guillemets
// - protected doubles kept: grammatical ("had had", "that that") and emphatic ("very very",
//   "no no", "ha ha", "да да", Finnish "joo joo", German "ja ja"); "can" is not protected
// - protected lists follow the candidate languages: German "ja ja" only with German, Finnish
//   "joo joo" only with Finnish
// - a word that merely starts like the next one is not a repeat ("the then")
// - text without a repeat comes back unchanged
// - a copy next to a hyphen is no repeat ("что что-то")
// - a phrase repeat made only of protected words is kept ("No no no no")
// - one-word repeats with every copy capitalised and longer than one letter are names ("Bora Bora")
//   but not English contractions ("I'm I'm going" -> "I'm going"), straight or curly apostrophe;
//   a dictionary spelling still keeps them
// - a repeat inside a dictionary spelling is kept ("tuk tuk", "Duran Duran")

import Testing
@testable import DictationCore

struct StuttersTests {
    static let en: [DictationLanguage] = [.english]
    static let ru: [DictationLanguage] = [.russian]

    static let cases: [(String, [DictationLanguage], String)] = [
        // One word
        ("I I think", en, "I think"),
        ("I, I think", en, "I think"),
        ("it's it's written", en, "it's written"),
        ("The, the plan.", en, "The plan."),
        ("The the plan", en, "The plan"),
        ("I I I think", en, "I think"),
        ("I can can do it", en, "I can do it"),
        ("я я думаю", ru, "я думаю"),
        ("это, это хорошо", ru, "это хорошо"),
        ("iPhone iPhone is new", en, "iPhone is new"),
        // Phrases
        ("I must I must check", en, "I must check"),
        ("I must, I must check", en, "I must check"),
        ("we need to, we need to fix", en, "we need to fix"),
        ("я хочу я хочу сказать", ru, "я хочу сказать"),
        ("I must, I must.", en, "I must."),
        ("Claude Code, Claude Code is here", en, "Claude Code is here"),
        // Boundaries block
        ("No. No, wait.", en, "No. No, wait."),
        ("Done? Done.", en, "Done? Done."),
        ("Stop! Stop it.", en, "Stop! Stop it."),
        ("Note: note this.", en, "Note: note this."),
        ("One; one more.", en, "One; one more."),
        ("Line\nline two", en, "Line\nline two"),
        // Digits
        ("5 5", en, "5 5"),
        ("20 20", en, "20 20"),
        ("v2 v2 ships", en, "v2 v2 ships"),
        // Quotes
        ("He said \"I I\" twice", en, "He said \"I I\" twice"),
        ("He said \u{201C}the the\u{201D} twice", en, "He said \u{201C}the the\u{201D} twice"),
        ("Он сказал \u{00AB}я я\u{00BB} дважды", ru, "Он сказал \u{00AB}я я\u{00BB} дважды"),
        // Protected doubles
        ("I had had enough", en, "I had had enough"),
        ("I know that that works", en, "I know that that works"),
        ("It is very very good", en, "It is very very good"),
        ("I really really like it", en, "I really really like it"),
        ("No no, not that one", en, "No no, not that one"),
        ("Yes yes, I know", en, "Yes yes, I know"),
        ("Ha ha, funny", en, "Ha ha, funny"),
        ("Bye bye now", en, "Bye bye now"),
        ("Да да, конечно", ru, "Да да, конечно"),
        ("Очень очень хорошо", ru, "Очень очень хорошо"),
        ("Joo joo, selvä", [.finnish], "Joo joo, selvä"),
        ("Ja ja, genau", [.german], "Ja ja, genau"),
        ("Ja ja, genau", en, "Ja, genau"),
        // Not repeats
        ("the then plan", en, "the then plan"),
        ("I like apples", en, "I like apples"),
        ("Hello  there ,odd spacing", en, "Hello  there ,odd spacing"),
        ("", en, ""),
        // Hyphens
        ("Я знаю, что что-то не так.", ru, "Я знаю, что что-то не так."),
        ("что что-нибудь", ru, "что что-нибудь"),
        ("well-known well-known", en, "well-known well-known"),
        // Protected phrases and new protected words
        ("No no no no", en, "No no no no"),
        ("Ha ha ha ha", en, "Ha ha ha ha"),
        ("It is much much better", en, "It is much much better"),
        ("Long long ago", en, "Long long ago"),
        ("Yeah, yeah", en, "Yeah, yeah"),
        ("Wait wait, stop", en, "Wait wait, stop"),
        ("Okay okay, fine", en, "Okay okay, fine"),
        ("Never never again", en, "Never never again"),
        ("Juu juu", [.finnish], "Juu juu"),
        ("Kyllä kyllä", [.finnish], "Kyllä kyllä"),
        // Names
        ("We flew to Bora Bora", en, "We flew to Bora Bora"),
        ("Walla Walla is a town", en, "Walla Walla is a town"),
        // English contractions are no names, with a straight or a curly apostrophe
        ("I'm I'm going", en, "I'm going"),
        ("I'll I'll go", en, "I'll go"),
        ("I've I've seen it", en, "I've seen it"),
        ("I'd I'd say so", en, "I'd say so"),
        ("I\u{2019}m I\u{2019}m going", en, "I\u{2019}m going"),
        ("I\u{2019}ll I\u{2019}ll go", en, "I\u{2019}ll go"),
        ("I\u{2019}ve I\u{2019}ve seen it", en, "I\u{2019}ve seen it"),
        ("I\u{2019}d I\u{2019}d say so", en, "I\u{2019}d say so"),
    ]

    static let dictionaryCases: [(String, [String], String)] = [
        ("we took a tuk tuk", ["tuk tuk"], "we took a tuk tuk"),
        ("we took a tuk tuk", [], "we took a tuk"),
        ("I like Duran Duran", ["Duran Duran"], "I like Duran Duran"),
        ("Claude Code, Claude Code is here", ["Claude Code"], "Claude Code is here"),
        ("we watched I'm I'm", ["I'm I'm"], "we watched I'm I'm"),
    ]

    @Test(arguments: dictionaryCases)
    func dictionarySpellings(_ input: String, _ written: [String], _ expected: String) {
        #expect(Stutters.remove(from: input, languages: Self.en, written: written) == expected)
    }

    @Test(arguments: cases)
    func table(_ input: String, _ languages: [DictationLanguage], _ expected: String) {
        #expect(Stutters.remove(from: input, languages: languages) == expected)
    }
}
