// Ported from mac/Tests/DictationCoreTests/StuttersTests.swift, case for case.
// Test list, written before the code (Mac). One table of input, the languages the take may be in, and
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

using static Cypher.Core.DictationLanguage;

namespace Cypher.Core.Tests;

public class StuttersTests
{
    private static readonly DictationLanguage[] En = [English];
    private static readonly DictationLanguage[] Ru = [Russian];

    public static TheoryData<string, DictationLanguage[], string> Cases => new()
    {
        // One word
        { "I I think", En, "I think" },
        { "I, I think", En, "I think" },
        { "it's it's written", En, "it's written" },
        { "The, the plan.", En, "The plan." },
        { "The the plan", En, "The plan" },
        { "I I I think", En, "I think" },
        { "I can can do it", En, "I can do it" },
        { "я я думаю", Ru, "я думаю" },
        { "это, это хорошо", Ru, "это хорошо" },
        { "iPhone iPhone is new", En, "iPhone is new" },
        // Phrases
        { "I must I must check", En, "I must check" },
        { "I must, I must check", En, "I must check" },
        { "we need to, we need to fix", En, "we need to fix" },
        { "я хочу я хочу сказать", Ru, "я хочу сказать" },
        { "I must, I must.", En, "I must." },
        { "Claude Code, Claude Code is here", En, "Claude Code is here" },
        // Boundaries block
        { "No. No, wait.", En, "No. No, wait." },
        { "Done? Done.", En, "Done? Done." },
        { "Stop! Stop it.", En, "Stop! Stop it." },
        { "Note: note this.", En, "Note: note this." },
        { "One; one more.", En, "One; one more." },
        { "Line\nline two", En, "Line\nline two" },
        // Digits
        { "5 5", En, "5 5" },
        { "20 20", En, "20 20" },
        { "v2 v2 ships", En, "v2 v2 ships" },
        // Quotes
        { "He said \"I I\" twice", En, "He said \"I I\" twice" },
        { "He said \u201Cthe the\u201D twice", En, "He said \u201Cthe the\u201D twice" },
        { "Он сказал \u00ABя я\u00BB дважды", Ru, "Он сказал \u00ABя я\u00BB дважды" },
        // Protected doubles
        { "I had had enough", En, "I had had enough" },
        { "I know that that works", En, "I know that that works" },
        { "It is very very good", En, "It is very very good" },
        { "I really really like it", En, "I really really like it" },
        { "No no, not that one", En, "No no, not that one" },
        { "Yes yes, I know", En, "Yes yes, I know" },
        { "Ha ha, funny", En, "Ha ha, funny" },
        { "Bye bye now", En, "Bye bye now" },
        { "Да да, конечно", Ru, "Да да, конечно" },
        { "Очень очень хорошо", Ru, "Очень очень хорошо" },
        { "Joo joo, selvä", [Finnish], "Joo joo, selvä" },
        { "Ja ja, genau", [German], "Ja ja, genau" },
        { "Ja ja, genau", En, "Ja, genau" },
        // Not repeats
        { "the then plan", En, "the then plan" },
        { "I like apples", En, "I like apples" },
        { "Hello  there ,odd spacing", En, "Hello  there ,odd spacing" },
        { "", En, "" },
        // Hyphens
        { "Я знаю, что что-то не так.", Ru, "Я знаю, что что-то не так." },
        { "что что-нибудь", Ru, "что что-нибудь" },
        { "well-known well-known", En, "well-known well-known" },
        // Protected phrases and new protected words
        { "No no no no", En, "No no no no" },
        { "Ha ha ha ha", En, "Ha ha ha ha" },
        { "It is much much better", En, "It is much much better" },
        { "Long long ago", En, "Long long ago" },
        { "Yeah, yeah", En, "Yeah, yeah" },
        { "Wait wait, stop", En, "Wait wait, stop" },
        { "Okay okay, fine", En, "Okay okay, fine" },
        { "Never never again", En, "Never never again" },
        { "Juu juu", [Finnish], "Juu juu" },
        { "Kyllä kyllä", [Finnish], "Kyllä kyllä" },
        // Names
        { "We flew to Bora Bora", En, "We flew to Bora Bora" },
        { "Walla Walla is a town", En, "Walla Walla is a town" },
        // English contractions are no names, with a straight or a curly apostrophe
        { "I'm I'm going", En, "I'm going" },
        { "I'll I'll go", En, "I'll go" },
        { "I've I've seen it", En, "I've seen it" },
        { "I'd I'd say so", En, "I'd say so" },
        { "I\u2019m I\u2019m going", En, "I\u2019m going" },
        { "I\u2019ll I\u2019ll go", En, "I\u2019ll go" },
        { "I\u2019ve I\u2019ve seen it", En, "I\u2019ve seen it" },
        { "I\u2019d I\u2019d say so", En, "I\u2019d say so" },
    };

    public static TheoryData<string, string[], string> DictionaryCases => new()
    {
        { "we took a tuk tuk", ["tuk tuk"], "we took a tuk tuk" },
        { "we took a tuk tuk", [], "we took a tuk" },
        { "I like Duran Duran", ["Duran Duran"], "I like Duran Duran" },
        { "Claude Code, Claude Code is here", ["Claude Code"], "Claude Code is here" },
        { "we watched I'm I'm", ["I'm I'm"], "we watched I'm I'm" },
    };

    [Theory, MemberData(nameof(DictionaryCases))]
    public void DictionarySpellings(string input, string[] written, string expected) =>
        Assert.Equal(expected, Stutters.Remove(input, En, written));

    [Theory, MemberData(nameof(Cases))]
    public void Table(string input, DictationLanguage[] languages, string expected) =>
        Assert.Equal(expected, Stutters.Remove(input, languages));
}
