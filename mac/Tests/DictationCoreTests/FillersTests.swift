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
// - v1.2 hesitation sounds: French "euh", "euhm", "heu"; Spanish and Italian "eh", Italian "ehm";
//   Polish "yy", "ee"; Ukrainian "е-е", "ее"; Greek "εε", "ε-ε", "εμ", "μμ"
// - never stripped: "я ем" (I eat) in Russian and Ukrainian, Russian "ее" (her), a single
//   Greek "ε", Bulgarian "е", German "eh" (anyway), also when combined with a language whose
//   sound it is
// - every language's sounds checked against a table of real short words of all 25 languages
// - verbal fillers (opt in): between commas, after a conjunction, opening and closing a
//   sentence, English, Russian and Finnish; bare "like" and prose never touched; "Like," alone
//   kept; only the candidate languages' phrases; text without a match byte identical
// - verbal fillers inside quotation marks stay (straight, curly, guillemets); one outside still goes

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
        // v1.2 languages
        ("Euh, je pense que oui.", [.french], "Je pense que oui."),
        ("C'est, euhm, bien.", [.french], "C'est, bien."),
        ("Heu, d'accord.", [.french], "D'accord."),
        ("Eh, creo que sí.", [.spanish], "Creo que sí."),
        ("Ehm, penso di sì.", [.italian], "Penso di sì."),
        ("Yy, myślę, że tak.", [.polish], "Myślę, że tak."),
        ("To jest, eee, dobre.", [.polish], "To jest, dobre."),
        ("Е-е, я думаю, що так.", [.ukrainian], "Я думаю, що так."),
        ("Це, еее, добре.", [.ukrainian], "Це, добре."),
        ("Εε, νομίζω ναι.", [.greek], "Νομίζω ναι."),
        ("Ε-ε, ναι.", [.greek], "Ναι."),
        ("Είναι, εμ, καλό.", [.greek], "Είναι, καλό."),
        ("Μμ, ναι.", [.greek], "Ναι."),
        // Real words that look like the new sounds
        ("Я ем суп.", [.russian], "Я ем суп."),
        ("Я ем суп.", [.ukrainian], "Я ем суп."),
        ("Я ем суп.", [.russian, .ukrainian], "Я ем суп."),
        ("Я видел ее вчера.", [.russian, .ukrainian], "Я видел ее вчера."),
        ("Ε, τι λες;", [.greek], "Ε, τι λες;"),
        ("Това е добре.", [.bulgarian, .ukrainian], "Това е добре."),
        ("Das ist eh klar.", [.german, .spanish], "Das ist eh klar."),
        ("Eh, creo que sí.", [.german, .spanish], "Eh, creo que sí."),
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

    /// Short real words of each language that look like a hesitation sound somewhere. None may be
    /// removed when its language is a candidate, whichever other language is selected with it.
    static let realWords: [(DictationLanguage, String)] = [
        (.german, "er"), (.german, "um"), (.german, "eh"),
        (.portuguese, "um"), (.dutch, "er"), (.danish, "er"), (.swedish, "er"),
        (.czech, "um"), (.slovak, "um"), (.slovenian, "um"), (.croatian, "um"),
        (.estonian, "öö"),
        (.russian, "ем"), (.russian, "ее"), (.ukrainian, "ем"), (.ukrainian, "є"), (.bulgarian, "е"),
        (.greek, "ε"), (.greek, "με"),
    ]

    @Test func realWordsSurviveEveryLanguagePair() {
        for (language, word) in Self.realWords {
            for other in DictationLanguage.allCases {
                let text = "x \(word) y"
                #expect(Fillers.remove(from: text, languages: [language, other]) == text, "\(word) (\(language)) with \(other)")
            }
        }
    }

    /// No language lists a sound that is a real word in that same language.
    @Test func noLanguageRemovesItsOwnRealWords() {
        for language in DictationLanguage.allCases {
            #expect(Fillers.removable(for: [language]).allSatisfy { !Fillers.realWords(language).contains($0) }, "\(language)")
        }
    }

    static let verbalCases: [(String, [DictationLanguage], String)] = [
        ("It is, you know, fine.", en, "It is, fine."),
        ("And, you know, then we left.", en, "And then we left."),
        ("We went, and, you know, then we left.", en, "We went, and then we left."),
        ("So, like, we shipped it.", en, "So we shipped it."),
        ("We tried, so, like, we left.", en, "We tried, so we left."),
        ("We tried, but, I mean, it failed.", en, "We tried, but it failed."),
        ("I mean, it works.", en, "It works."),
        ("You know, I mean, it works.", en, "It works."),
        ("It works, you know.", en, "It works."),
        ("It was big, like.", en, "It was big."),
        ("Basically, we ship.", en, "We ship."),
        ("We ship. Like, today.", en, "We ship. Today."),
        ("Is it done, you know?", en, "Is it done?"),
        // Never touched
        ("I like apples.", en, "I like apples."),
        ("It looks like a bug.", en, "It looks like a bug."),
        ("Do it like a normal hold.", en, "Do it like a normal hold."),
        ("Like a normal hold.", en, "Like a normal hold."),
        ("Like,", en, "Like,"),
        ("You know the answer.", en, "You know the answer."),
        ("I mean it.", en, "I mean it."),
        ("Do you know, or not?", en, "Do you know, or not?"),
        ("It is, you know, fine.", [.russian], "It is, you know, fine."),
        // Russian
        ("Типа, я не знаю.", [.russian], "Я не знаю."),
        ("Это, короче, сложно.", [.russian], "Это, сложно."),
        ("И, как бы, потом ушли.", [.russian], "И потом ушли."),
        ("В общем, всё готово.", [.russian], "Всё готово."),
        ("Ну типа, всё.", [.russian], "Всё."),
        ("Ну короче, всё готово.", [.russian], "Всё готово."),
        ("Всё готово, знаешь.", [.russian], "Всё готово."),
        ("Я знаешь кого видел.", [.russian], "Я знаешь кого видел."),
        // Finnish
        ("Niinku, mä en tiedä.", [.finnish], "Mä en tiedä."),
        ("Se on, tota, hyvä.", [.finnish], "Se on, hyvä."),
        ("Ja, niin kuin, sitten lähdettiin.", [.finnish], "Ja sitten lähdettiin."),
        ("Se on hyvä, silleen.", [.finnish], "Se on hyvä."),
        ("Tavallaan, se toimii.", [.finnish], "Se toimii."),
        // Quoted text is never touched, and the text around it keeps its spaces, marks and case
        ("He said \"It is, you know, fine.\"", en, "He said \"It is, you know, fine.\""),
        ("He said \u{201C}It is, you know, fine.\u{201D}", en, "He said \u{201C}It is, you know, fine.\u{201D}"),
        ("He said \u{00AB}It is, you know, fine.\u{00BB}", en, "He said \u{00AB}It is, you know, fine.\u{00BB}"),
        ("You know, he said \"It is, you know, fine.\" and left.", en, "He said \"It is, you know, fine.\" and left."),
        ("He said, you know, \"I mean, it works.\"", en, "He said, \"I mean, it works.\""),
        ("\"I mean, it works\", he said, you know.", en, "\"I mean, it works\", he said."),
        ("\"It works\", you know.", en, "\"It works\"."),
        ("\"One\", you know, \"two\".", en, "\"One\", \"two\"."),
        // No match: byte identical
        ("Hello  there ,odd spacing", en, "Hello  there ,odd spacing"),
    ]

    @Test(arguments: verbalCases)
    func verbal(_ input: String, _ languages: [DictationLanguage], _ expected: String) {
        #expect(Fillers.removeVerbal(from: input, languages: languages) == expected)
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
