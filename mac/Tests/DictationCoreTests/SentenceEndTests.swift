// Test list, written before the code:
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

import Testing
@testable import DictationCore

struct SentenceEndTests {
    struct Row: Sendable, CustomTestStringConvertible {
        let input: String
        let output: String
        var testDescription: String { "\"\(input)\"" }
    }

    static let rows: [Row] = [
        // Finished statements, every alphabet.
        Row(input: "Once it's good I will release it", output: "Once it's good I will release it."),
        Row(input: "It is not like super long, but just a bit longer", output: "It is not like super long, but just a bit longer."),
        Row(input: "Когда всё будет готово, я это выпущу", output: "Когда всё будет готово, я это выпущу."),
        Row(input: "Θα σου στείλω το αρχείο αύριο", output: "Θα σου στείλω το αρχείο αύριο."),
        Row(input: "The meeting starts at 5", output: "The meeting starts at 5."),
        Row(input: "First part is done. Now the second one starts", output: "First part is done. Now the second one starts."),
        // Short fragments: a field value or a search, not a sentence.
        Row(input: "Tomorrow", output: "Tomorrow"),
        Row(input: "Anna Virtanen", output: "Anna Virtanen"),
        Row(input: "Flights to Paris", output: "Flights to Paris"),
        Row(input: "Завтра в пять", output: "Завтра в пять"),
        Row(input: "Dr. Smith", output: "Dr. Smith"),
        // Already ended.
        Row(input: "I will release it.", output: "I will release it."),
        Row(input: "Can you send me the file?", output: "Can you send me the file?"),
        Row(input: "That is really great news!", output: "That is really great news!"),
        Row(input: "And then it just stopped…", output: "And then it just stopped…"),
        Row(input: "Τι ώρα είναι η συνάντηση;", output: "Τι ώρα είναι η συνάντηση;"),
        // The speaker continues.
        Row(input: "We need three things from you,", output: "We need three things from you,"),
        Row(input: "Here is the list of tasks:", output: "Here is the list of tasks:"),
        Row(input: "This is the first part of it;", output: "This is the first part of it;"),
        Row(input: "This is the first part of it -", output: "This is the first part of it -"),
        // Closing brackets and quotes.
        Row(input: "Send it to the client (the new one)", output: "Send it to the client (the new one)."),
        Row(input: "He said it is called “Cypher”", output: "He said it is called “Cypher”."),
        Row(input: "Он сказал, что это «просто тест»", output: "Он сказал, что это «просто тест»."),
        Row(input: "He said it is \"fine\"", output: "He said it is \"fine\"."),
        Row(input: "I told him everything (it was done.)", output: "I told him everything (it was done.)"),
        Row(input: "And then she asked “are you sure?”", output: "And then she asked “are you sure?”"),
        // Not a word end.
        Row(input: "And then he wrote \"", output: "And then he wrote \""),
        Row(input: "", output: ""),
        Row(input: "...", output: "..."),
    ]

    @Test(arguments: rows) func close(_ row: Row) {
        #expect(SentenceEnd.close(row.input) == row.output)
    }

    @Test func onlyThePeriodIsAdded() {
        let input = "so, we ship it on Tuesday, right after the call with Anna"
        let output = SentenceEnd.close(input)
        #expect(output == input + ".")
    }

    @Test func midThoughtTakesStayOpen() {
        #expect(SentenceEnd.close("So what I wanted to say is that", language: .english) == "So what I wanted to say is that")
        #expect(SentenceEnd.close("We should send it to the", language: .english) == "We should send it to the")
        #expect(SentenceEnd.close("I will ask Anna and", language: .english) == "I will ask Anna and")
        #expect(SentenceEnd.close("Я хотел сказать, что", language: .russian) == "Я хотел сказать, что")
        #expect(SentenceEnd.close("Мы отправим это завтра в", language: .russian) == "Мы отправим это завтра в")
        #expect(SentenceEnd.close("So what I wanted to say is that") == "So what I wanted to say is that")
        // Finished statements still close.
        #expect(SentenceEnd.close("We ship it on Friday", language: .english) == "We ship it on Friday.")
        #expect(SentenceEnd.close("Мы отправим это завтра", language: .russian) == "Мы отправим это завтра.")
        // "de" leaves a French sentence open, not an English one.
        #expect(SentenceEnd.close("We met the team of Rene de", language: .english) == "We met the team of Rene de.")
    }
}
