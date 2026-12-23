// Ported from mac/Tests/DictationCoreTests/FillersTests.swift, case for case.
// Test list, written before the code (Mac). One table of input, the languages the take may be in, and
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

using static Cypher.Core.DictationLanguage;

namespace Cypher.Core.Tests;

public class FillersTests
{
    private static readonly DictationLanguage[] En = [English];

    public static TheoryData<string, DictationLanguage[], string> Cases => new()
    {
        // English
        { "Uh, I think we should go.", En, "I think we should go." },
        { "I think, um, we should go.", En, "I think, we should go." },
        { "We should go, uh.", En, "We should go." },
        { "I uh think so.", En, "I think so." },
        { "Um, uh, so we go.", En, "So we go." },
        { "Ummm, uhh, okay.", En, "Okay." },
        { "Erm, the error is here.", En, "The error is here." },
        { "Er, the plan.", En, "The plan." },
        { "We go. Uh. Then we stop.", En, "We go. Then we stop." },
        { "Uh.", En, "" },
        { "Hmm, mhm.", En, "" },
        { "Mm, sounds good. Hmmm, maybe not.", En, "Sounds good. Maybe not." },
        { "Ah, I see.", En, "I see." },
        { "Ah yes, that one.", En, "Ah yes, that one." },
        { "Ah! Um, there it is.", En, "Ah! There it is." },
        { "We went there, ah, twice.", En, "We went there, twice." },
        { "Is it ready, uhm?", En, "Is it ready?" },
        // Russian
        { "Э-э, я думаю, эм, что да.", [Russian], "Я думаю, что да." },
        { "Мм, ну да.", [Russian], "Ну да." },
        { "Это, эмм, сложно.", [Russian], "Это, сложно." },
        { "Ну, м-м, ладно.", [Russian], "Ну, ладно." },
        // Finnish
        { "Öö, mä luulen, ööh, että joo.", [Finnish], "Mä luulen, että joo." },
        { "Se on ööm hyvä.", [Finnish], "Se on hyvä." },
        // German: "er" (he) and "um" (at, around) are words
        { "Er kommt morgen.", [German], "Er kommt morgen." },
        { "Ich komme um fünf.", [German], "Ich komme um fünf." },
        { "Er ist da, um zu helfen.", [German], "Er ist da, um zu helfen." },
        { "Äh, ich komme um fünf.", [German], "Ich komme um fünf." },
        { "Das ist, ähm, gut.", [German], "Das ist, gut." },
        { "Hmm, er ist da.", [German], "Er ist da." },
        // Portuguese: "um" is the article
        { "Eu tenho um carro.", [Portuguese], "Eu tenho um carro." },
        { "Um livro, uh, novo.", [Portuguese], "Um livro, novo." },
        // Dutch: "er" means there
        { "Er is een probleem.", [Dutch], "Er is een probleem." },
        { "Uhm, er is niets.", [Dutch], "Er is niets." },
        // Danish: "er" is "is"
        { "Det er godt.", [Danish], "Det er godt." },
        // Several Latin languages selected: the take could be any of them
        { "Uh, er kommt um fünf.", [English, German], "Er kommt um fünf." },
        { "Erm, I think so.", [English, German], "I think so." },
        { "I think um so.", [English, Portuguese], "I think um so." },
        { "Öö, mä luulen.", [Estonian, Finnish], "Öö, mä luulen." },
        { "Ööh, mä luulen.", [Estonian, Finnish], "Mä luulen." },
        // Words that only contain the letters, quotes, real words
        { "The umbrella has an error.", En, "The umbrella has an error." },
        { "Uhura said \"hmmm\" twice.", En, "Uhura said \"hmmm\" twice." },
        { "He said \u201CUh\u201D on purpose.", En, "He said \u201CUh\u201D on purpose." },
        { "Uh-oh, that broke.", En, "Uh-oh, that broke." },
        { "Like, you know, niinku, whatever.", En, "Like, you know, niinku, whatever." },
        { "Ну, это да.", [Russian], "Ну, это да." },
        { "To err is human. Hmmph.", En, "To err is human. Hmmph." },
        // v1.2 languages
        { "Euh, je pense que oui.", [French], "Je pense que oui." },
        { "C'est, euhm, bien.", [French], "C'est, bien." },
        { "Heu, d'accord.", [French], "D'accord." },
        { "Eh, creo que sí.", [Spanish], "Creo que sí." },
        { "Ehm, penso di sì.", [Italian], "Penso di sì." },
        { "Yy, myślę, że tak.", [Polish], "Myślę, że tak." },
        { "To jest, eee, dobre.", [Polish], "To jest, dobre." },
        { "Е-е, я думаю, що так.", [Ukrainian], "Я думаю, що так." },
        { "Це, еее, добре.", [Ukrainian], "Це, добре." },
        { "Εε, νομίζω ναι.", [Greek], "Νομίζω ναι." },
        { "Ε-ε, ναι.", [Greek], "Ναι." },
        { "Είναι, εμ, καλό.", [Greek], "Είναι, καλό." },
        { "Μμ, ναι.", [Greek], "Ναι." },
        // Real words that look like the new sounds
        { "Я ем суп.", [Russian], "Я ем суп." },
        { "Я ем суп.", [Ukrainian], "Я ем суп." },
        { "Я ем суп.", [Russian, Ukrainian], "Я ем суп." },
        { "Я видел ее вчера.", [Russian, Ukrainian], "Я видел ее вчера." },
        { "Ε, τι λες;", [Greek], "Ε, τι λες;" },
        { "Това е добре.", [Bulgarian, Ukrainian], "Това е добре." },
        { "Das ist eh klar.", [German, Spanish], "Das ist eh klar." },
        { "Eh, creo que sí.", [German, Spanish], "Eh, creo que sí." },
        // No fillers: byte identical, even with odd spacing
        { "Hello  there ,odd spacing", En, "Hello  there ,odd spacing" },
        { "Really?! Yes.", En, "Really?! Yes." },
    };

    [Theory, MemberData(nameof(Cases))]
    public void Table(string input, DictationLanguage[] languages, string expected) =>
        Assert.Equal(expected, Fillers.Remove(input, languages));

    [Fact]
    public void OtherPunctuationKeptWhenFillersPresent() =>
        Assert.Equal("Really?! Yes.", Fillers.Remove("Really?! Um, yes.", En));

    /// <summary>
    /// Short real words of each language that look like a hesitation sound somewhere. None may be
    /// removed when its language is a candidate, whichever other language is selected with it.
    /// </summary>
    private static readonly (DictationLanguage Language, string Word)[] RealWords =
    [
        (German, "er"), (German, "um"), (German, "eh"),
        (Portuguese, "um"), (Dutch, "er"), (Danish, "er"), (Swedish, "er"),
        (Czech, "um"), (Slovak, "um"), (Slovenian, "um"), (Croatian, "um"),
        (Estonian, "öö"),
        (Russian, "ем"), (Russian, "ее"), (Ukrainian, "ем"), (Ukrainian, "є"), (Bulgarian, "е"),
        (Greek, "ε"), (Greek, "με"),
    ];

    [Fact]
    public void RealWordsSurviveEveryLanguagePair()
    {
        foreach (var (language, word) in RealWords)
        {
            foreach (var other in DictationLanguages.All)
            {
                var text = $"x {word} y";
                Assert.True(Fillers.Remove(text, [language, other]) == text, $"{word} ({language}) with {other}");
            }
        }
    }

    /// <summary>No language lists a sound that is a real word in that same language.</summary>
    [Fact]
    public void NoLanguageRemovesItsOwnRealWords()
    {
        foreach (var language in DictationLanguages.All)
            Assert.True(Fillers.Removable([language]).All(p => !Fillers.RealWords(language).Contains(p)), language.ToString());
    }

    public static TheoryData<string, DictationLanguage[], string> VerbalCases => new()
    {
        { "It is, you know, fine.", En, "It is, fine." },
        { "And, you know, then we left.", En, "And then we left." },
        { "We went, and, you know, then we left.", En, "We went, and then we left." },
        { "So, like, we shipped it.", En, "So we shipped it." },
        { "We tried, so, like, we left.", En, "We tried, so we left." },
        { "We tried, but, I mean, it failed.", En, "We tried, but it failed." },
        { "I mean, it works.", En, "It works." },
        { "You know, I mean, it works.", En, "It works." },
        { "It works, you know.", En, "It works." },
        { "It was big, like.", En, "It was big." },
        { "Basically, we ship.", En, "We ship." },
        { "We ship. Like, today.", En, "We ship. Today." },
        { "Is it done, you know?", En, "Is it done?" },
        // Never touched
        { "I like apples.", En, "I like apples." },
        { "It looks like a bug.", En, "It looks like a bug." },
        { "Do it like a normal hold.", En, "Do it like a normal hold." },
        { "Like a normal hold.", En, "Like a normal hold." },
        { "Like,", En, "Like," },
        { "You know the answer.", En, "You know the answer." },
        { "I mean it.", En, "I mean it." },
        { "Do you know, or not?", En, "Do you know, or not?" },
        { "It is, you know, fine.", [Russian], "It is, you know, fine." },
        // Russian
        { "Типа, я не знаю.", [Russian], "Я не знаю." },
        { "Это, короче, сложно.", [Russian], "Это, сложно." },
        { "И, как бы, потом ушли.", [Russian], "И потом ушли." },
        { "В общем, всё готово.", [Russian], "Всё готово." },
        { "Ну типа, всё.", [Russian], "Всё." },
        { "Ну короче, всё готово.", [Russian], "Всё готово." },
        { "Всё готово, знаешь.", [Russian], "Всё готово." },
        { "Я знаешь кого видел.", [Russian], "Я знаешь кого видел." },
        // Finnish
        { "Niinku, mä en tiedä.", [Finnish], "Mä en tiedä." },
        { "Se on, tota, hyvä.", [Finnish], "Se on, hyvä." },
        { "Ja, niin kuin, sitten lähdettiin.", [Finnish], "Ja sitten lähdettiin." },
        { "Se on hyvä, silleen.", [Finnish], "Se on hyvä." },
        { "Tavallaan, se toimii.", [Finnish], "Se toimii." },
        // Quoted text is never touched, and the text around it keeps its spaces, marks and case
        { "He said \"It is, you know, fine.\"", En, "He said \"It is, you know, fine.\"" },
        { "He said \u201CIt is, you know, fine.\u201D", En, "He said \u201CIt is, you know, fine.\u201D" },
        { "He said \u00ABIt is, you know, fine.\u00BB", En, "He said \u00ABIt is, you know, fine.\u00BB" },
        { "You know, he said \"It is, you know, fine.\" and left.", En, "He said \"It is, you know, fine.\" and left." },
        { "He said, you know, \"I mean, it works.\"", En, "He said, \"I mean, it works.\"" },
        { "\"I mean, it works\", he said, you know.", En, "\"I mean, it works\", he said." },
        { "\"It works\", you know.", En, "\"It works\"." },
        { "\"One\", you know, \"two\".", En, "\"One\", \"two\"." },
        // No match: byte identical
        { "Hello  there ,odd spacing", En, "Hello  there ,odd spacing" },
    };

    [Theory, MemberData(nameof(VerbalCases))]
    public void Verbal(string input, DictationLanguage[] languages, string expected) =>
        Assert.Equal(expected, Fillers.RemoveVerbal(input, languages));

    [Fact]
    public void CandidateLanguages()
    {
        // One language: known.
        Assert.Equal([English], Fillers.Candidates([English], null));
        // One alphabet, several languages: the engine cannot tell them apart.
        Assert.Equal([English, German], Fillers.Candidates([English, German], null));
        // The choice settles the alphabet; languages of the other alphabet drop out.
        Assert.Equal([Russian], Fillers.Candidates([English, Russian], Russian));
        Assert.Equal([English, German], Fillers.Candidates([English, German, Russian], English));
    }
}
