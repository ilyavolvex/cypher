// Ported from dictation-own/Tests/DictationCoreTests/SentenceEndTests.swift, case for case.
// Test list, written before the code (Mac):
// - a finished statement of 4 or more words ending on a letter gets one "."
// - the same in Cyrillic and Greek, and ending on a digit
// - 1 to 3 words stay as they are (search boxes and form fields): "tomorrow", "Anna Virtanen"
// - text already ending in . ! ? … (also the Greek question mark ";") is unchanged
// - text ending in a comma, colon, semicolon or dash (the speaker continues) is unchanged
// - a closing bracket or quote: the period goes after it; a mark inside it counts as an end
// - an opening quote at the end is not a word end
// - empty text and punctuation-only text are unchanged
// - nothing but the final "." changes: words, capitals and inner punctuation stay
// - a take released mid-thought, ending on an article, conjunction, preposition or possessive
//   of its language, gets no period (en, ru and the other listed languages); a word that is
//   only open in another language still gets one when the language is known

using static Cypher.Core.DictationLanguage;

namespace Cypher.Core.Tests;

public class SentenceEndTests
{
    public static TheoryData<string, string> Rows => new()
    {
        // Finished statements, every alphabet.
        { "Once it's good I will release it", "Once it's good I will release it." },
        { "It is not like super long, but just a bit longer", "It is not like super long, but just a bit longer." },
        { "Когда всё будет готово, я это выпущу", "Когда всё будет готово, я это выпущу." },
        { "Θα σου στείλω το αρχείο αύριο", "Θα σου στείλω το αρχείο αύριο." },
        { "The meeting starts at 5", "The meeting starts at 5." },
        { "First part is done. Now the second one starts", "First part is done. Now the second one starts." },
        // Short fragments: a field value or a search, not a sentence.
        { "Tomorrow", "Tomorrow" },
        { "Anna Virtanen", "Anna Virtanen" },
        { "Flights to Paris", "Flights to Paris" },
        { "Завтра в пять", "Завтра в пять" },
        { "Dr. Smith", "Dr. Smith" },
        // Already ended.
        { "I will release it.", "I will release it." },
        { "Can you send me the file?", "Can you send me the file?" },
        { "That is really great news!", "That is really great news!" },
        { "And then it just stopped…", "And then it just stopped…" },
        { "Τι ώρα είναι η συνάντηση;", "Τι ώρα είναι η συνάντηση;" },
        // The speaker continues.
        { "We need three things from you,", "We need three things from you," },
        { "Here is the list of tasks:", "Here is the list of tasks:" },
        { "This is the first part of it;", "This is the first part of it;" },
        { "This is the first part of it -", "This is the first part of it -" },
        // Closing brackets and quotes.
        { "Send it to the client (the new one)", "Send it to the client (the new one)." },
        { "He said it is called “Cypher”", "He said it is called “Cypher”." },
        { "Он сказал, что это «просто тест»", "Он сказал, что это «просто тест»." },
        { "He said it is \"fine\"", "He said it is \"fine\"." },
        { "I told him everything (it was done.)", "I told him everything (it was done.)" },
        { "And then she asked “are you sure?”", "And then she asked “are you sure?”" },
        // Not a word end.
        { "And then he wrote \"", "And then he wrote \"" },
        { "", "" },
        { "...", "..." },
    };

    [Theory, MemberData(nameof(Rows))]
    public void Close(string input, string output) => Assert.Equal(output, SentenceEnd.Close(input));

    [Fact]
    public void OnlyThePeriodIsAdded()
    {
        const string input = "so, we ship it on Tuesday, right after the call with Anna";
        Assert.Equal(input + ".", SentenceEnd.Close(input));
    }

    [Fact]
    public void MidThoughtTakesStayOpen()
    {
        Assert.Equal("So what I wanted to say is that", SentenceEnd.Close("So what I wanted to say is that", English));
        Assert.Equal("We should send it to the", SentenceEnd.Close("We should send it to the", English));
        Assert.Equal("I will ask Anna and", SentenceEnd.Close("I will ask Anna and", English));
        Assert.Equal("Я хотел сказать, что", SentenceEnd.Close("Я хотел сказать, что", Russian));
        Assert.Equal("Мы отправим это завтра в", SentenceEnd.Close("Мы отправим это завтра в", Russian));
        Assert.Equal("So what I wanted to say is that", SentenceEnd.Close("So what I wanted to say is that"));
        // Finished statements still close.
        Assert.Equal("We ship it on Friday.", SentenceEnd.Close("We ship it on Friday", English));
        Assert.Equal("Мы отправим это завтра.", SentenceEnd.Close("Мы отправим это завтра", Russian));
        // "de" leaves a French sentence open, not an English one.
        Assert.Equal("We met the team of Rene de.", SentenceEnd.Close("We met the team of Rene de", English));
    }
}
