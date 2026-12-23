// Test list, written before the code:
// Context known (text before the cursor or the selection):
// - empty field, line start, after a space, after an opening bracket or quote: no space
// - after a sentence end (also behind a closing quote or bracket): space, capital kept
// - mid sentence (letter, digit, comma, colon, closing quote without sentence end): space, first
//   word lowered unless it is "I", a name, a word with inner capitals or a dictionary word
// - after a space that follows a mid sentence word: no space, first word lowered
// - straight quotes: opening after a space, closing after a word
// - dictation starting with closing punctuation: never a space
// Context unknown (fallback on our last paste):
// - no earlier paste, other app, older than the window: nothing added
// - same app, in the window, nothing since: space; capital from how our last paste ended
// - Return typed since: no space
// - other activity since: space only after a finished sentence, capital kept
// - our last paste ended with its trailing space: no leading space; the first word is lowered
//   when the text before that space is mid sentence, and keeps its capital after a sentence end
// Trailing space (owner decision: every dictation ends with one, so typing can go on by hand):
// - added with known and unknown context, and after text that starts with punctuation
// - not added when the text ends with a line break
// - not added when the next character is known to be a space, a line break or closing
//   punctuation; added when it is unknown, at the end of the field, or a letter
// Dictionary: a multi-word entry ("Claude Code") keeps the capital of its first word
// apply: leading space, first letter, trailing space; only the first letter changes;
// applyWithoutTrailingSpace is the same without the trailing space (History, clipboard)

import Testing
@testable import DictationCore

struct JoinerTests {
    struct Row: Sendable, CustomTestStringConvertible {
        let before: String
        let text: String
        let space: Bool
        let lower: Bool
        var testDescription: String { "\"\(before)\" + \"\(text)\"" }
    }

    static let known: [Row] = [
        Row(before: "", text: "Hello there.", space: false, lower: false),
        Row(before: "First line\n", text: "Next one.", space: false, lower: false),
        Row(before: "Done.", text: "Then we go.", space: true, lower: false),
        Row(before: "Really?", text: "Yes.", space: true, lower: false),
        Row(before: "Stop!", text: "Now.", space: true, lower: false),
        Row(before: "Wait…", text: "Okay.", space: true, lower: false),
        Row(before: "He said \u{201C}go.\u{201D}", text: "So we went.", space: true, lower: false),
        Row(before: "(It works.)", text: "Good.", space: true, lower: false),
        Row(before: "We met", text: "Then we left.", space: true, lower: true),
        Row(before: "We met,", text: "Then we left.", space: true, lower: true),
        Row(before: "Notes:", text: "Buy milk.", space: true, lower: true),
        Row(before: "Version 2", text: "Is out.", space: true, lower: true),
        Row(before: "We met ", text: "Then we left.", space: false, lower: true),
        Row(before: "Done. ", text: "Then we left.", space: false, lower: false),
        Row(before: "(", text: "See below.", space: false, lower: false),
        Row(before: "Say \u{201C}", text: "Hello.", space: false, lower: false),
        Row(before: "Say \"", text: "Hello.", space: false, lower: false),
        Row(before: "the \"word\"", text: "Is fine.", space: true, lower: true),
        Row(before: "We met", text: "I think so.", space: true, lower: false),
        Row(before: "We met", text: "I'm late.", space: true, lower: false),
        Row(before: "We met", text: "AI is here.", space: true, lower: false),
        Row(before: "We met", text: "iPhone users.", space: true, lower: false),
        Row(before: "We met", text: "Acme today.", space: true, lower: false),
        Row(before: "We met", text: ", and then left.", space: false, lower: false),
        Row(before: "Done.", text: ". Okay", space: false, lower: false),
    ]

    @Test(arguments: known) func contextKnown(_ row: Row) {
        let d = Joiner.decide(context: .known(before: row.before), app: "a", now: 0, last: nil, activity: .none,
                              text: row.text, keepCapitals: ["Acme"])
        #expect(d.space == row.space)
        #expect(d.lowercaseFirst == row.lower)
    }

    @Test func namesKeepTheirCapital() {
        let d = Joiner.decide(context: .known(before: "We met"), app: "a", now: 0, last: nil, activity: .none,
                              text: "Anna Smith came from London.")
        #expect(d.space)
        #expect(!d.lowercaseFirst)
    }

    // Fallback

    private func fallback(last: Joiner.LastPaste?, app: String = "notes", now: Double = 100,
                          activity: Joiner.Activity = .none, text: String = "Then we go.") -> Joiner.Decision {
        Joiner.decide(context: .unknown, app: app, now: now, last: last, activity: activity, text: text)
    }

    private let sentence = Joiner.LastPaste(app: "notes", time: 90, text: "We met.")
    private let open = Joiner.LastPaste(app: "notes", time: 90, text: "We met and")

    @Test func fallbackNeedsAnEarlierPasteInTheSameAppAndWindow() {
        #expect(fallback(last: nil) == Joiner.Decision(space: false, lowercaseFirst: false, trailingSpace: true, reason: "no context, no earlier paste"))
        #expect(!fallback(last: sentence, app: "terminal").space)
        #expect(!fallback(last: sentence, now: 90 + Joiner.window + 1).space)
        #expect(fallback(last: sentence, now: 90 + Joiner.window).space)
    }

    @Test func fallbackContinuesOurLastPaste() {
        let afterSentence = fallback(last: sentence)
        #expect(afterSentence.space && !afterSentence.lowercaseFirst)
        let midSentence = fallback(last: open)
        #expect(midSentence.space && midSentence.lowercaseFirst)
        #expect(!fallback(last: open, text: "I agree.").lowercaseFirst)
    }

    @Test func fallbackAfterReturnAddsNothing() {
        #expect(!fallback(last: sentence, activity: .typedReturn).space)
    }

    @Test func fallbackWhenUnsureSpacesOnlyAfterASentence() {
        let a = fallback(last: sentence, activity: .other)
        #expect(a.space && !a.lowercaseFirst)
        let b = fallback(last: open, activity: .other)
        #expect(!b.space && !b.lowercaseFirst)
    }

    @Test func fallbackAfterOurTrailingSpace() {
        let afterSentence = fallback(last: Joiner.LastPaste(app: "notes", time: 90, text: "We met. "))
        #expect(!afterSentence.space && !afterSentence.lowercaseFirst)
        let midSentence = fallback(last: Joiner.LastPaste(app: "notes", time: 90, text: "We met and "))
        #expect(!midSentence.space && midSentence.lowercaseFirst)
        #expect(!fallback(last: Joiner.LastPaste(app: "notes", time: 90, text: "We met and "), text: "I agree.").lowercaseFirst)
        // Unsure where the cursor is: still no second space.
        #expect(!fallback(last: Joiner.LastPaste(app: "notes", time: 90, text: "We met. "), activity: .other).space)
    }

    @Test func everyDictationEndsWithOneSpace() {
        #expect(Joiner.decide(context: .known(before: "We met"), app: "a", now: 0, last: nil, activity: .none, text: "Then we left.").trailingSpace)
        #expect(Joiner.decide(context: .known(before: ""), app: "a", now: 0, last: nil, activity: .none, text: "Hello.").trailingSpace)
        #expect(fallback(last: nil).trailingSpace)
        #expect(fallback(last: sentence).trailingSpace)
        #expect(Joiner.decide(context: .known(before: "We met"), app: "a", now: 0, last: nil, activity: .none, text: ", and left").trailingSpace)
    }

    /// A take that is only a spoken "new line" or "new paragraph" pastes the break alone.
    @Test func lineBreakTakePastesExactly() {
        for text in ["\n", "\n\n"] {
            for before in ["Hello there.", "We met", "We met ", ""] {
                let d = Joiner.decide(context: .known(before: before), app: "a", now: 0, last: nil, activity: .none, text: text)
                #expect(Joiner.apply(d, to: text) == text, "after \(before.debugDescription)")
            }
            let fallback = Joiner.decide(context: .unknown, app: "a", now: 10, last: Joiner.LastPaste(app: "a", time: 5, text: "We met. "),
                                         activity: .none, text: text)
            #expect(Joiner.apply(fallback, to: text) == text)
        }
    }

    @Test func noTrailingSpaceAfterALineBreak() {
        #expect(!Joiner.decide(context: .known(before: ""), app: "a", now: 0, last: nil, activity: .none, text: "List:\n").trailingSpace)
    }

    @Test func trailingSpaceDependsOnWhatFollows() {
        func trailing(_ following: Joiner.Following) -> Bool {
            Joiner.decide(context: .known(before: "We met"), following: following, app: "a", now: 0, last: nil, activity: .none,
                          text: "Then we left").trailingSpace
        }
        #expect(trailing(.unknown))
        #expect(trailing(.end))
        #expect(trailing(.character("w")))
        #expect(trailing(.character("(")))
        #expect(!trailing(.character(" ")))
        #expect(!trailing(.character("\n")))
        for mark: Character in [",", ".", "!", "?", ";", ":", ")", "]", "\u{201D}", "\u{00BB}", "\u{2026}"] {
            #expect(!trailing(.character(mark)), "\(mark)")
        }
    }

    @Test func multiWordDictionaryEntryKeepsItsCapital() {
        let d = Joiner.decide(context: .known(before: "We use"), app: "a", now: 0, last: nil, activity: .none,
                              text: "Claude Code every day.", keepCapitals: ["Claude Code"])
        #expect(d.space && !d.lowercaseFirst)
        let other = Joiner.decide(context: .known(before: "We use"), app: "a", now: 0, last: nil, activity: .none,
                                  text: "Clouds every day.", keepCapitals: ["Claude Code"])
        #expect(other.lowercaseFirst)
    }

    @Test func applyAddsSpacesAndLowersOneLetter() {
        let d = Joiner.Decision(space: true, lowercaseFirst: true, trailingSpace: true, reason: "")
        #expect(Joiner.apply(d, to: "Then We go. Next.") == " then We go. Next. ")
        #expect(Joiner.applyWithoutTrailingSpace(d, to: "Then We go. Next.") == " then We go. Next.")
        #expect(Joiner.apply(Joiner.Decision(space: false, lowercaseFirst: false, reason: ""), to: "Then.") == "Then.")
    }
}
