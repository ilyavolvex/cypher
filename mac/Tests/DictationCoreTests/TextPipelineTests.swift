// Test list, written before the code. The whole pipeline as the paste and the live preview run
// it (without SentenceEnd and Joiner):
// - fillers go before repeats are judged: "I, um, I must" -> "I must"
// - two mishearings that the dictionary turns into one spelling collapse to one copy
// - spoken line breaks end up with a capital after them
// - dictionary casing ("macOS", "iPhone") survives a sentence start
// - verbal fillers only with their switch; repeats only with the fillers switch
// - standalone "i" with English
// - broken punctuation is cleaned

import Testing
@testable import DictationCore

struct TextPipelineTests {
    struct Row: Sendable, CustomTestStringConvertible {
        let input: String
        let output: String
        var removeFillers = true
        var removeVerbalFillers = false
        var languages: [DictationLanguage] = [.english]
        var testDescription: String { "\"\(input)\"" }
    }

    static let entries = [
        DictionaryEntry(written: "Claude Code", heard: "cloud code, clot quote, clot cot"),
        DictionaryEntry(written: "macOS"),
        DictionaryEntry(written: "iPhone", heard: "i phone"),
        DictionaryEntry(written: "Duran Duran"),
    ]

    static let rows: [Row] = [
        Row(input: "I, um, I must check it.", output: "I must check it."),
        Row(input: "clot quote, clot cot is great.", output: "Claude Code is great."),
        Row(input: "First point. New paragraph. Second point.", output: "First point.\n\nSecond point."),
        Row(input: "Hello, new line, world", output: "Hello,\nWorld"),
        Row(input: "Items: new line, first", output: "Items:\nFirst"),
        Row(input: "New line.", output: "\n"),
        Row(input: "New paragraph.", output: "\n\n"),
        Row(input: "Hi John, new line, thanks.", output: "Hi John,\nThanks."),
        Row(input: "First line, new line, second line", output: "First line,\nSecond line"),
        Row(input: "First point. New line. Second.", output: "First point.\nSecond."),
        Row(input: "Add a new line of code.", output: "Add a new line of code."),
        Row(input: "macos is great. i phone too.", output: "macOS is great. iPhone too."),
        Row(input: "so i think, you know, it works.", output: "So I think, it works.", removeVerbalFillers: true),
        Row(input: "so i think, you know, it works.", output: "So I think, you know, it works."),
        Row(input: "I I think so.", output: "I think so."),
        Row(input: "I like duran duran a lot.", output: "I like Duran Duran a lot."),
        Row(input: "The answer is no. Uh, we should go.", output: "The answer is no. We should go."),
        Row(input: "He wrote \"so i think\" there.", output: "He wrote \"so i think\" there."),
        Row(input: "I I think so.", output: "I I think so.", removeFillers: false),
        Row(input: "Uh, I I think so.", output: "Uh, I I think so.", removeFillers: false),
        Row(input: "yes , really ..", output: "Yes, really."),
        Row(input: "Я ем суп, новая строка, потом чай", output: "Я ем суп,\nПотом чай", languages: [.russian]),
    ]

    @Test(arguments: rows) func pipeline(_ row: Row) {
        #expect(TextPipeline.apply(row.input, languages: row.languages, removeFillers: row.removeFillers,
                                   removeVerbalFillers: row.removeVerbalFillers, entries: Self.entries) == row.output)
    }
}
