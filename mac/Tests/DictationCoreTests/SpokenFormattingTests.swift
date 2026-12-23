// Test list, written before the code. One table of input, the languages the take may be in, and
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

import Testing
@testable import DictationCore

struct SpokenFormattingTests {
    static let en: [DictationLanguage] = [.english]
    static let ru: [DictationLanguage] = [.russian]

    static let cases: [(String, [DictationLanguage], String)] = [
        ("First point. New paragraph. Second point.", en, "First point.\n\nSecond point."),
        ("First point. New line. Second.", en, "First point.\nSecond."),
        ("First point, new line, second point.", en, "First point,\nsecond point."),
        ("Hello, new line, world", en, "Hello,\nworld"),
        ("Hi John, new line, thanks.", en, "Hi John,\nthanks."),
        ("Items: new line, first", en, "Items:\nfirst"),
        ("New paragraph.", en, "\n\n"),
        ("New line.", en, "\n"),
        ("new line", en, "\n"),
        ("Done. New line. New line. Next.", en, "Done.\n\nNext."),
        ("Привет. Новый абзац. Как дела?", ru, "Привет.\n\nКак дела?"),
        ("Привет, новая строка, мир", ru, "Привет,\nмир"),
        // Prose
        ("Add a new line of code.", en, "Add a new line of code."),
        ("Look at the new paragraph.", en, "Look at the new paragraph."),
        ("We need new lines.", en, "We need new lines."),
        ("Write it on a new line.", en, "Write it on a new line."),
        ("Take the, new line.", en, "Take the, new line."),
        ("Next, new line, please.", en, "Next, new line, please."),
        // Language
        ("Hello. New line. World.", ru, "Hello. New line. World."),
        ("Привет. Новая строка. Мир.", en, "Привет. Новая строка. Мир."),
        ("Hello. New line. World.", [.english, .russian], "Hello.\nWorld."),
    ]

    @Test(arguments: cases)
    func table(_ input: String, _ languages: [DictationLanguage], _ expected: String) {
        #expect(SpokenFormatting.apply(input, languages: languages) == expected)
    }
}
