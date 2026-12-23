// Ported from mac/Tests/DictationCoreTests/TextPipelineTests.swift, case for case.
// Test list, written before the code (Mac). The whole pipeline as the paste and the live preview run
// it (without SentenceEnd and Joiner):
// - fillers go before repeats are judged: "I, um, I must" -> "I must"
// - two mishearings that the dictionary turns into one spelling collapse to one copy
// - spoken line breaks end up with a capital after them
// - dictionary casing ("macOS", "iPhone") survives a sentence start
// - verbal fillers only with their switch; repeats only with the fillers switch
// - standalone "i" with English
// - broken punctuation is cleaned

using static Cypher.Core.DictationLanguage;

namespace Cypher.Core.Tests;

public class TextPipelineTests
{
    private static readonly DictationLanguage[] En = [English];

    private static readonly DictionaryEntry[] Entries =
    [
        new("Claude Code", "cloud code, clot quote, clot cot"),
        new("macOS"),
        new("iPhone", "i phone"),
        new("Duran Duran"),
    ];

    /// <summary>Input, output, removeFillers, removeVerbalFillers, languages (the Mac's Row defaults: true, false, English).</summary>
    public static TheoryData<string, string, bool, bool, DictationLanguage[]> Rows => new()
    {
        { "I, um, I must check it.", "I must check it.", true, false, En },
        { "clot quote, clot cot is great.", "Claude Code is great.", true, false, En },
        { "First point. New paragraph. Second point.", "First point.\n\nSecond point.", true, false, En },
        { "Hello, new line, world", "Hello,\nWorld", true, false, En },
        { "Items: new line, first", "Items:\nFirst", true, false, En },
        { "New line.", "\n", true, false, En },
        { "New paragraph.", "\n\n", true, false, En },
        { "Hi John, new line, thanks.", "Hi John,\nThanks.", true, false, En },
        { "First line, new line, second line", "First line,\nSecond line", true, false, En },
        { "First point. New line. Second.", "First point.\nSecond.", true, false, En },
        { "Add a new line of code.", "Add a new line of code.", true, false, En },
        { "macos is great. i phone too.", "macOS is great. iPhone too.", true, false, En },
        { "so i think, you know, it works.", "So I think, it works.", true, true, En },
        { "so i think, you know, it works.", "So I think, you know, it works.", true, false, En },
        { "I I think so.", "I think so.", true, false, En },
        { "I like duran duran a lot.", "I like Duran Duran a lot.", true, false, En },
        { "The answer is no. Uh, we should go.", "The answer is no. We should go.", true, false, En },
        { "He wrote \"so i think\" there.", "He wrote \"so i think\" there.", true, false, En },
        { "I I think so.", "I I think so.", false, false, En },
        { "Uh, I I think so.", "Uh, I I think so.", false, false, En },
        { "yes , really ..", "Yes, really.", true, false, En },
        { "Я ем суп, новая строка, потом чай", "Я ем суп,\nПотом чай", true, false, [Russian] },
    };

    [Theory, MemberData(nameof(Rows))]
    public void Pipeline(string input, string output, bool removeFillers, bool removeVerbalFillers, DictationLanguage[] languages) =>
        Assert.Equal(output, TextPipeline.Apply(input, languages, removeFillers, removeVerbalFillers, Entries));
}
