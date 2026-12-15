// Ported from dictation-own/Tests/DictationCoreTests/FillersTests.swift, case for case.
// Test list, written before the code (Mac). One table of input, the languages the take may be
// in, and expected output covering:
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
        { "He said “Uh” on purpose.", En, "He said “Uh” on purpose." },
        { "Uh-oh, that broke.", En, "Uh-oh, that broke." },
        { "Like, you know, niinku, whatever.", En, "Like, you know, niinku, whatever." },
        { "Ну, это да.", [Russian], "Ну, это да." },
        { "To err is human. Hmmph.", En, "To err is human. Hmmph." },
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
