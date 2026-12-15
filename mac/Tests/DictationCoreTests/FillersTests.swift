// Test list, written before the code. One table of input, the languages the take may be in, and
// expected output covering:
// - sentence start, between commas, sentence end, mid sentence, repeated fillers, stretched
//   spellings, a sentence that was only a filler, text that was only filler
// - English, Russian and Finnish hesitation sounds in their own language
// - words that merely contain the letters, quoted words, real words that must stay
//   ("like", "you know", "ну", "niinku")
// - text without fillers staying byte identical
// - filler-shaped real words kept in the language they belong to: German "er" and "um",
//   Portuguese "um", Dutch "er", Danish "er", Estonian "öö"
// - German "äh" and "ähm" removed in German
// - several languages of one alphabet selected (the take's language is not known): only fillers
//   that are no real word in any of them go
// - which languages a take may be in, from the selection and the language choice

import Testing
@testable import DictationCore

struct FillersTests {
    static let en: [DictationLanguage] = [.english]

    static let cases: [(String, [DictationLanguage], String)] = [
        // English
        ("Uh, I think we should go.", en, "I think we should go."),
        ("I think, um, we should go.", en, "I think, we should go."),
        ("We should go, uh.", en, "We should go."),
        ("I uh think so.", en, "I think so."),
        ("Um, uh, so we go.", en, "So we go."),
        ("Ummm, uhh, okay.", en, "Okay."),
        ("Erm, the error is here.", en, "The error is here."),
        ("Er, the plan.", en, "The plan."),
        ("We go. Uh. Then we stop.", en, "We go. Then we stop."),
        ("Uh.", en, ""),
        ("Hmm, mhm.", en, ""),
        ("Mm, sounds good. Hmmm, maybe not.", en, "Sounds good. Maybe not."),
        ("Ah, I see.", en, "I see."),
        ("Ah yes, that one.", en, "Ah yes, that one."),
        ("Ah! Um, there it is.", en, "Ah! There it is."),
        ("We went there, ah, twice.", en, "We went there, twice."),
        ("Is it ready, uhm?", en, "Is it ready?"),
        // Russian
        ("Э-э, я думаю, эм, что да.", [.russian], "Я думаю, что да."),
        ("Мм, ну да.", [.russian], "Ну да."),
        ("Это, эмм, сложно.", [.russian], "Это, сложно."),
        ("Ну, м-м, ладно.", [.russian], "Ну, ладно."),
        // Finnish
        ("Öö, mä luulen, ööh, että joo.", [.finnish], "Mä luulen, että joo."),
        ("Se on ööm hyvä.", [.finnish], "Se on hyvä."),
        // German: "er" (he) and "um" (at, around) are words
        ("Er kommt morgen.", [.german], "Er kommt morgen."),
        ("Ich komme um fünf.", [.german], "Ich komme um fünf."),
        ("Er ist da, um zu helfen.", [.german], "Er ist da, um zu helfen."),
        ("Äh, ich komme um fünf.", [.german], "Ich komme um fünf."),
        ("Das ist, ähm, gut.", [.german], "Das ist, gut."),
        ("Hmm, er ist da.", [.german], "Er ist da."),
        // Portuguese: "um" is the article
        ("Eu tenho um carro.", [.portuguese], "Eu tenho um carro."),
        ("Um livro, uh, novo.", [.portuguese], "Um livro, novo."),
        // Dutch: "er" means there
        ("Er is een probleem.", [.dutch], "Er is een probleem."),
        ("Uhm, er is niets.", [.dutch], "Er is niets."),
        // Danish: "er" is "is"
        ("Det er godt.", [.danish], "Det er godt."),
        // Several Latin languages selected: the take could be any of them
        ("Uh, er kommt um fünf.", [.english, .german], "Er kommt um fünf."),
        ("Erm, I think so.", [.english, .german], "I think so."),
        ("I think um so.", [.english, .portuguese], "I think um so."),
        ("Öö, mä luulen.", [.estonian, .finnish], "Öö, mä luulen."),
        ("Ööh, mä luulen.", [.estonian, .finnish], "Mä luulen."),
        // Words that only contain the letters, quotes, real words
        ("The umbrella has an error.", en, "The umbrella has an error."),
        ("Uhura said \"hmmm\" twice.", en, "Uhura said \"hmmm\" twice."),
        ("He said \u{201C}Uh\u{201D} on purpose.", en, "He said \u{201C}Uh\u{201D} on purpose."),
        ("Uh-oh, that broke.", en, "Uh-oh, that broke."),
        ("Like, you know, niinku, whatever.", en, "Like, you know, niinku, whatever."),
        ("Ну, это да.", [.russian], "Ну, это да."),
        ("To err is human. Hmmph.", en, "To err is human. Hmmph."),
        // No fillers: byte identical, even with odd spacing
        ("Hello  there ,odd spacing", en, "Hello  there ,odd spacing"),
        ("Really?! Yes.", en, "Really?! Yes."),
    ]

    @Test(arguments: cases)
    func table(_ input: String, _ languages: [DictationLanguage], _ expected: String) {
        #expect(Fillers.remove(from: input, languages: languages) == expected)
    }

    @Test func otherPunctuationKeptWhenFillersPresent() {
        #expect(Fillers.remove(from: "Really?! Um, yes.", languages: Self.en) == "Really?! Yes.")
    }

    @Test func candidateLanguages() {
        // One language: known.
        #expect(Fillers.candidates(selection: [.english], decided: nil) == [.english])
        // One alphabet, several languages: the engine cannot tell them apart.
        #expect(Fillers.candidates(selection: [.english, .german], decided: nil) == [.english, .german])
        // The choice settles the alphabet; languages of the other alphabet drop out.
        #expect(Fillers.candidates(selection: [.english, .russian], decided: .russian) == [.russian])
        #expect(Fillers.candidates(selection: [.english, .german, .russian], decided: .english) == [.english, .german])
    }
}
