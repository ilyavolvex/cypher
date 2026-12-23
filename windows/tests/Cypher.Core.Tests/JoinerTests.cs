// Ported from mac/Tests/DictationCoreTests/JoinerTests.swift, case for case.
// Test list, written before the code (Mac):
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

using Cypher.Core;
using static Cypher.Core.Joiner;

namespace Cypher.Core.Tests;

public class JoinerTests
{
    public static TheoryData<string, string, bool, bool> Known => new()
    {
        { "", "Hello there.", false, false },
        { "First line\n", "Next one.", false, false },
        { "Done.", "Then we go.", true, false },
        { "Really?", "Yes.", true, false },
        { "Stop!", "Now.", true, false },
        { "Wait…", "Okay.", true, false },
        { "He said “go.”", "So we went.", true, false },
        { "(It works.)", "Good.", true, false },
        { "We met", "Then we left.", true, true },
        { "We met,", "Then we left.", true, true },
        { "Notes:", "Buy milk.", true, true },
        { "Version 2", "Is out.", true, true },
        { "We met ", "Then we left.", false, true },
        { "Done. ", "Then we left.", false, false },
        { "(", "See below.", false, false },
        { "Say “", "Hello.", false, false },
        { "Say \"", "Hello.", false, false },
        { "the \"word\"", "Is fine.", true, true },
        { "We met", "I think so.", true, false },
        { "We met", "I'm late.", true, false },
        { "We met", "AI is here.", true, false },
        { "We met", "iPhone users.", true, false },
        { "We met", "Acme today.", true, false },
        { "We met", ", and then left.", false, false },
        { "Done.", ". Okay", false, false },
    };

    [Theory, MemberData(nameof(Known))]
    public void ContextKnown(string before, string text, bool space, bool lower)
    {
        var d = Decide(new Context.Known(before), "a", 0, null, Activity.None, text, keepCapitals: ["Acme"]);
        Assert.Equal(space, d.Space);
        Assert.Equal(lower, d.LowercaseFirst);
    }

    /// <summary>
    /// On the Mac Apple's tagger knows "Anna" is a name. Windows has no such tagger built in, so
    /// the check is a seam (<see cref="INameTagger"/>); a stand-in plays the Mac tagger's answer.
    /// </summary>
    [Fact]
    public void NamesKeepTheirCapital()
    {
        var d = Decide(new Context.Known("We met"), "a", 0, null, Activity.None, "Anna Smith came from London.", names: new Names("Anna"));
        Assert.True(d.Space);
        Assert.False(d.LowercaseFirst);
        // Without a tagger nothing marks "Anna" as a name.
        Assert.True(Decide(new Context.Known("We met"), "a", 0, null, Activity.None, "Anna Smith came from London.").LowercaseFirst);
    }

    // Fallback

    private static Decision Fallback(LastPaste? last, string app = "notes", double now = 100,
                                     Activity activity = Activity.None, string text = "Then we go.") =>
        Decide(new Context.Unknown(), app, now, last, activity, text);

    private static readonly LastPaste Sentence = new("notes", 90, "We met.");
    private static readonly LastPaste Open = new("notes", 90, "We met and");

    [Fact]
    public void FallbackNeedsAnEarlierPasteInTheSameAppAndWindow()
    {
        Assert.Equal(new Decision(false, false, true, "no context, no earlier paste"), Fallback(null));
        Assert.False(Fallback(Sentence, app: "terminal").Space);
        Assert.False(Fallback(Sentence, now: 90 + Window + 1).Space);
        Assert.True(Fallback(Sentence, now: 90 + Window).Space);
    }

    [Fact]
    public void FallbackContinuesOurLastPaste()
    {
        var afterSentence = Fallback(Sentence);
        Assert.True(afterSentence.Space && !afterSentence.LowercaseFirst);
        var midSentence = Fallback(Open);
        Assert.True(midSentence.Space && midSentence.LowercaseFirst);
        Assert.False(Fallback(Open, text: "I agree.").LowercaseFirst);
    }

    [Fact]
    public void FallbackAfterReturnAddsNothing() => Assert.False(Fallback(Sentence, activity: Activity.TypedReturn).Space);

    [Fact]
    public void FallbackWhenUnsureSpacesOnlyAfterASentence()
    {
        var a = Fallback(Sentence, activity: Activity.Other);
        Assert.True(a.Space && !a.LowercaseFirst);
        var b = Fallback(Open, activity: Activity.Other);
        Assert.True(!b.Space && !b.LowercaseFirst);
    }

    [Fact]
    public void FallbackAfterOurTrailingSpace()
    {
        var afterSentence = Fallback(new LastPaste("notes", 90, "We met. "));
        Assert.True(!afterSentence.Space && !afterSentence.LowercaseFirst);
        var midSentence = Fallback(new LastPaste("notes", 90, "We met and "));
        Assert.True(!midSentence.Space && midSentence.LowercaseFirst);
        Assert.False(Fallback(new LastPaste("notes", 90, "We met and "), text: "I agree.").LowercaseFirst);
        // Unsure where the cursor is: still no second space.
        Assert.False(Fallback(new LastPaste("notes", 90, "We met. "), activity: Activity.Other).Space);
    }

    [Fact]
    public void EveryDictationEndsWithOneSpace()
    {
        Assert.True(Decide(new Context.Known("We met"), "a", 0, null, Activity.None, "Then we left.").TrailingSpace);
        Assert.True(Decide(new Context.Known(""), "a", 0, null, Activity.None, "Hello.").TrailingSpace);
        Assert.True(Fallback(null).TrailingSpace);
        Assert.True(Fallback(Sentence).TrailingSpace);
        Assert.True(Decide(new Context.Known("We met"), "a", 0, null, Activity.None, ", and left").TrailingSpace);
    }

    /// <summary>A take that is only a spoken "new line" or "new paragraph" pastes the break alone.</summary>
    [Fact]
    public void LineBreakTakePastesExactly()
    {
        foreach (var text in new[] { "\n", "\n\n" })
        {
            foreach (var before in new[] { "Hello there.", "We met", "We met ", "" })
            {
                var d = Decide(new Context.Known(before), "a", 0, null, Activity.None, text);
                Assert.True(Apply(d, text) == text, $"after {before}");
            }
            var fallback = Decide(new Context.Unknown(), "a", 10, new LastPaste("a", 5, "We met. "), Activity.None, text);
            Assert.Equal(text, Apply(fallback, text));
        }
    }

    [Fact]
    public void NoTrailingSpaceAfterALineBreak() =>
        Assert.False(Decide(new Context.Known(""), "a", 0, null, Activity.None, "List:\n").TrailingSpace);

    [Fact]
    public void TrailingSpaceDependsOnWhatFollows()
    {
        static bool Trailing(Following following) =>
            Decide(new Context.Known("We met"), "a", 0, null, Activity.None, "Then we left", following: following).TrailingSpace;
        Assert.True(Trailing(new Following.Unknown()));
        Assert.True(Trailing(new Following.End()));
        Assert.True(Trailing(new Following.Character("w")));
        Assert.True(Trailing(new Following.Character("(")));
        Assert.False(Trailing(new Following.Character(" ")));
        Assert.False(Trailing(new Following.Character("\n")));
        foreach (var mark in new[] { ",", ".", "!", "?", ";", ":", ")", "]", "”", "»", "…" })
            Assert.False(Trailing(new Following.Character(mark)), mark);
    }

    [Fact]
    public void MultiWordDictionaryEntryKeepsItsCapital()
    {
        var d = Decide(new Context.Known("We use"), "a", 0, null, Activity.None, "Claude Code every day.", keepCapitals: ["Claude Code"]);
        Assert.True(d.Space && !d.LowercaseFirst);
        var other = Decide(new Context.Known("We use"), "a", 0, null, Activity.None, "Clouds every day.", keepCapitals: ["Claude Code"]);
        Assert.True(other.LowercaseFirst);
    }

    [Fact]
    public void ApplyAddsSpacesAndLowersOneLetter()
    {
        var d = new Decision(true, true, true, "");
        Assert.Equal(" then We go. Next. ", Apply(d, "Then We go. Next."));
        Assert.Equal(" then We go. Next.", ApplyWithoutTrailingSpace(d, "Then We go. Next."));
        Assert.Equal("Then.", Apply(new Decision(false, false, ""), "Then."));
    }

    /// <summary>A stand-in for Apple's name tagger: the first word is a name when it is in the list.</summary>
    internal sealed class Names(params string[] names) : INameTagger
    {
        public bool StartsWithName(string text) => names.Any(n => text.StartsWith(n + " ", StringComparison.Ordinal) || text == n);
    }
}
