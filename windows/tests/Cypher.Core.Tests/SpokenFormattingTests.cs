// Ported from mac/Tests/DictationCoreTests/SpokenFormattingTests.swift, case for case.
// Test list, written before the code (Mac). One table of input, the languages the take may be in, and
// expected output of SpokenFormatting alone (capitals after the break are TextTidy's job, see
// TextPipelineTests):
// - "new paragraph" and "new line" between sentences, after a comma, after a colon
// - the mark before the command stays, marks and spaces after it go
// - a whole take that is only the command
// - two commands in a row
// - Russian "новый абзац" and "новая строка"
// - prose never matches: "add a new line of code", "look at the new paragraph", "new lines"
// - a determiner right before the mark blocks ("the, new line")
// - English commands only with English a candidate, Russian only with Russian

using static Cypher.Core.DictationLanguage;

namespace Cypher.Core.Tests;

public class SpokenFormattingTests
{
    private static readonly DictationLanguage[] En = [English];
    private static readonly DictationLanguage[] Ru = [Russian];

    public static TheoryData<string, DictationLanguage[], string> Cases => new()
    {
        { "First point. New paragraph. Second point.", En, "First point.\n\nSecond point." },
        { "First point. New line. Second.", En, "First point.\nSecond." },
        { "First point, new line, second point.", En, "First point,\nsecond point." },
        { "Hello, new line, world", En, "Hello,\nworld" },
        { "Hi John, new line, thanks.", En, "Hi John,\nthanks." },
        { "Items: new line, first", En, "Items:\nfirst" },
        { "New paragraph.", En, "\n\n" },
        { "New line.", En, "\n" },
        { "new line", En, "\n" },
        { "Done. New line. New line. Next.", En, "Done.\n\nNext." },
        { "Привет. Новый абзац. Как дела?", Ru, "Привет.\n\nКак дела?" },
        { "Привет, новая строка, мир", Ru, "Привет,\nмир" },
        // Prose
        { "Add a new line of code.", En, "Add a new line of code." },
        { "Look at the new paragraph.", En, "Look at the new paragraph." },
        { "We need new lines.", En, "We need new lines." },
        { "Write it on a new line.", En, "Write it on a new line." },
        { "Take the, new line.", En, "Take the, new line." },
        { "Next, new line, please.", En, "Next, new line, please." },
        // Language
        { "Hello. New line. World.", Ru, "Hello. New line. World." },
        { "Привет. Новая строка. Мир.", En, "Привет. Новая строка. Мир." },
        { "Hello. New line. World.", [English, Russian], "Hello.\nWorld." },
    };

    [Theory, MemberData(nameof(Cases))]
    public void Table(string input, DictationLanguage[] languages, string expected) =>
        Assert.Equal(expected, SpokenFormatting.Apply(input, languages));
}
