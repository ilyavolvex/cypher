namespace Cypher.Core;

/// <summary>
/// Tells whether a dictation opens with a name. The Mac app asks Apple's NaturalLanguage tagger
/// (personal, place or organisation name at the first word); Windows has no built-in
/// equivalent, so the app supplies its own. Without one, only "I", inner capitals and the
/// user's dictionary keep a capital.
/// </summary>
public interface INameTagger
{
    /// <summary>True when the first word of <paramref name="text"/> is a person, place or organisation name.</summary>
    bool StartsWithName(string text);
}

/// <summary>
/// Decides how a dictation joins the text around the cursor: whether it needs a leading space,
/// whether its first word should lose the capital because it continues a sentence, and whether
/// it ends with a space so the user can go on typing by hand.
///
/// The trailing space is the normal case: every dictation ends with exactly one, unless it ends
/// with a line break, or the character right after the cursor is already a space or closing
/// punctuation (when that can be read). Because our own pastes end with a space, the leading
/// space is mostly a backup, for text the user typed by hand or an older paste.
///
/// The preferred source is the text right before the cursor, read through the accessibility
/// API. Apps that do not expose it (many web and Electron apps, terminals) fall back to what
/// this app pasted last: same app, a few minutes ago, nothing since that suggests the cursor
/// moved. No word is changed except the case of the first letter.
/// </summary>
public static class Joiner
{
    /// <summary>What is known about the insertion point.</summary>
    public abstract record Context
    {
        private Context() { }

        /// <summary>
        /// Text before the cursor (or before the selection being replaced). Empty at the start of
        /// the field. Only the end matters, so a short tail is enough.
        /// </summary>
        public sealed record Known(string Before) : Context;

        public sealed record Unknown : Context;
    }

    /// <summary>What comes right after the cursor (or after the selection being replaced).</summary>
    public abstract record Following
    {
        private Following() { }

        /// <summary>Could not be read: the trailing space is added.</summary>
        public sealed record Unknown : Following;

        /// <summary>The cursor is at the end of the field.</summary>
        public sealed record End : Following;

        /// <summary>One Character (a text element, as Swift counts characters).</summary>
        public sealed record Character(string Value) : Following;
    }

    /// <summary>Our own last paste, for the fallback. <c>Text</c> is exactly what was pasted, trailing space included.</summary>
    public sealed record LastPaste(string App, double Time, string Text);

    /// <summary>What the user did in between, seen from outside the target app.</summary>
    public enum Activity
    {
        None,
        /// <summary>Typed something; the last key was Return (so the cursor is at a line start).</summary>
        TypedReturn,
        /// <summary>Typed, clicked or switched apps: the cursor may be anywhere now.</summary>
        Other,
    }

    /// <param name="TrailingSpace">One space after the dictation.</param>
    /// <param name="Reason">A few words for the timing log.</param>
    public readonly record struct Decision(bool Space, bool LowercaseFirst, bool TrailingSpace, string Reason)
    {
        public Decision(bool space, bool lowercaseFirst, string reason) : this(space, lowercaseFirst, false, reason) { }
    }

    /// <summary>The fallback trusts our last paste for this long (seconds).</summary>
    public const double Window = 180;

    /// <summary>How the text before the insertion point ends.</summary>
    internal enum EndingKind { Empty, LineBreak, Opener, Whitespace, SentenceEnd, MidSentence }

    /// <summary>What comes before trailing spaces, for the capital only.</summary>
    internal enum Before { Start, SentenceEnd, MidSentence }

    /// <param name="After">Only meaningful for <see cref="EndingKind.Whitespace"/>.</param>
    internal readonly record struct Ending(EndingKind Kind, Before After = Before.Start);

    /// <param name="following">Swift's second parameter; last here because C# optional parameters come last.</param>
    /// <param name="names">The name check the Mac app gets from Apple's tagger; null skips it.</param>
    public static Decision Decide(Context context, string app, double now, LastPaste? last, Activity activity, string text,
                                  IEnumerable<string>? keepCapitals = null, Following? following = null, INameTagger? names = null)
    {
        var keep = new HashSet<string>(keepCapitals ?? [], SwiftText.CanonicalComparer);
        var decision = Leading(context, app, now, last, activity, text, keep, names);
        return decision with { TrailingSpace = NeedsTrailingSpace(text, following ?? new Following.Unknown()) };
    }

    /// <summary>
    /// One space after the dictation, so typing can go on by hand. Not after a line break (the
    /// next line starts clean), and not when what follows the cursor is known to be a space or
    /// punctuation that closes, which already separates or must stay attached.
    /// </summary>
    internal static bool NeedsTrailingSpace(string text, Following following)
    {
        if (SwiftText.Last(text) is not { } last || SwiftText.IsWhitespace(last)) return false;
        if (following is Following.Character(var next) && (SwiftText.IsWhitespace(next) || AttachingPunctuation.Contains(next))) return false;
        return true;
    }

    /// <summary>The leading space and the capital.</summary>
    private static Decision Leading(Context context, string app, double now, LastPaste? last, Activity activity,
                                   string text, HashSet<string> keepCapitals, INameTagger? names)
    {
        // Text that starts with closing punctuation attaches to what is before it.
        if (SwiftText.First(text) is { } first && AttachingPunctuation.Contains(first))
            return new Decision(false, false, "text starts with punctuation");
        // A spoken "new line" or "new paragraph" at the start: the break itself separates, a
        // space before it would be left dangling at the end of the line above.
        if (SwiftText.First(text) is { } firstCharacter && SwiftText.IsNewline(firstCharacter))
            return new Decision(false, false, "text starts with a line break");
        bool canLower = FirstWordCanBeLowercased(text, keepCapitals, names);
        switch (context)
        {
            case Context.Known(var before):
                var ending = EndingOf(before);
                switch (ending.Kind)
                {
                    case EndingKind.Empty: return new Decision(false, false, "field start");
                    case EndingKind.LineBreak: return new Decision(false, false, "line start");
                    case EndingKind.Opener: return new Decision(false, false, "after opening bracket or quote");
                    case EndingKind.Whitespace:
                        bool lower = ending.After == Before.MidSentence && canLower;
                        return new Decision(false, lower, "after a space" + (lower ? ", mid sentence" : ""));
                    case EndingKind.SentenceEnd: return new Decision(true, false, "space after sentence end");
                    default: return new Decision(true, canLower, "space mid sentence");
                }
            default:
                if (last is null) return new Decision(false, false, "no context, no earlier paste");
                if (last.App != app) return new Decision(false, false, "no context, other app");
                if (now - last.Time > Window) return new Decision(false, false, "no context, last paste too old");
                var end = EndingOf(last.Text);
                switch (activity)
                {
                    case Activity.TypedReturn:
                        return new Decision(false, false, "fallback, Return typed since");
                    case Activity.Other:
                        // Unsure where the cursor is: a stray space after a finished sentence is the lesser harm.
                        bool space = end.Kind == EndingKind.SentenceEnd;
                        return new Decision(space, false, "fallback, activity since" + (space ? ", space after sentence end" : ""));
                    default:
                        switch (end.Kind)
                        {
                            case EndingKind.SentenceEnd: return new Decision(true, false, "fallback, space after sentence end");
                            case EndingKind.MidSentence: return new Decision(true, canLower, "fallback, space mid sentence");
                            // Our last paste ended with its trailing space: no second one, and the
                            // capital is decided by the text before that space.
                            case EndingKind.Whitespace:
                                bool lower = end.After == Before.MidSentence && canLower;
                                return new Decision(false, lower, "fallback, after our trailing space" + (lower ? ", mid sentence" : ""));
                            default: return new Decision(false, false, "fallback, last paste ended open");
                        }
                }
        }
    }

    /// <summary>The dictation as it is pasted: leading space, first letter, trailing space.</summary>
    public static string Apply(Decision decision, string text) =>
        ApplyWithoutTrailingSpace(decision, text) + (decision.TrailingSpace ? " " : "");

    /// <summary>
    /// The same without the trailing space: what History keeps and what goes on the clipboard
    /// when the paste is impossible.
    /// </summary>
    public static string ApplyWithoutTrailingSpace(Decision decision, string text)
    {
        var output = text;
        if (decision.LowercaseFirst && SwiftText.First(output) is { } first)
            output = SwiftText.Lowercased(first) + output[first.Length..];
        return decision.Space ? " " + output : output;
    }

    // Character classes. Each member is one Character; single scalars, so ordinal lookup matches Swift.

    internal static readonly HashSet<string> Openers = ["(", "[", "{", "\u201C", "\u2018", "\u00AB", "\u201E", "\u201A", "\u00BF", "\u00A1"];
    /// <summary>Closing quotes and brackets. Shared with <see cref="SentenceEnd"/>, which looks behind them too.</summary>
    internal static readonly HashSet<string> Closers = [")", "]", "}", "\u201D", "\u2019", "\u00BB", "\"", "'"];
    /// <summary>Punctuation that belongs to the word before it: no space goes in front of it.</summary>
    internal static readonly HashSet<string> AttachingPunctuation = [",", ".", ";", ":", "!", "?", ")", "]", "}", "\u201D", "\u2019", "\u00BB", "\u2026"];
    internal static readonly HashSet<string> SentenceEnders = [".", "!", "?", "\u2026"];

    internal static Ending EndingOf(string text)
    {
        var chars = SwiftText.Characters(text);
        if (chars.Count == 0) return new Ending(EndingKind.Empty);
        var last = chars[^1];
        if (SwiftText.IsNewline(last)) return new Ending(EndingKind.LineBreak);
        if (SwiftText.IsWhitespace(last))
        {
            int keep = chars.Count;
            while (keep > 0 && SwiftText.IsWhitespace(chars[keep - 1]) && !SwiftText.IsNewline(chars[keep - 1])) keep--;
            var after = EndingOf(string.Concat(chars.Take(keep))).Kind switch
            {
                EndingKind.Empty or EndingKind.LineBreak or EndingKind.Opener => Before.Start,
                EndingKind.SentenceEnd => Before.SentenceEnd,
                _ => Before.MidSentence,
            };
            return new Ending(EndingKind.Whitespace, after);
        }
        if (Openers.Contains(last)) return new Ending(EndingKind.Opener);
        // A straight quote opens when it follows a space or starts the text.
        if (last == "\"" || last == "'")
        {
            var before = chars.Count > 1 ? chars[^2] : null;
            if (before is null || SwiftText.IsWhitespace(before) || Openers.Contains(before)) return new Ending(EndingKind.Opener);
        }
        // "He left." and "(He left.)" both end a sentence.
        var mark = Enumerable.Reverse(chars).SkipWhile(Closers.Contains).FirstOrDefault();
        if (mark is not null && SentenceEnders.Contains(mark)) return new Ending(EndingKind.SentenceEnd);
        return new Ending(EndingKind.MidSentence);
    }

    /// <summary>
    /// The capital stays on "I", on names, on words written with inner capitals (AI, iPhone) and
    /// on the user's dictionary words; any other first word may continue a sentence in lower case.
    /// </summary>
    internal static bool FirstWordCanBeLowercased(string text, HashSet<string> keepCapitals, INameTagger? names)
    {
        var wordChars = SwiftText.Characters(text)
            .TakeWhile(c => SwiftText.IsLetter(c) || SwiftText.IsNumber(c) || c == "'" || c == "\u2019").ToList();
        if (wordChars.Count == 0 || !SwiftText.IsUppercase(wordChars[0])) return false;
        var word = string.Concat(wordChars);
        var parts = SwiftText.Split(word, c => c == "'" || c == "\u2019");
        var stem = parts.Count > 0 ? parts[0] : word;
        if (stem == "I") return false;
        if (wordChars.Skip(1).Any(SwiftText.IsUppercase)) return false;
        if (keepCapitals.Contains(stem) || keepCapitals.Contains(word)) return false;
        // A dictionary entry of several words ("Claude Code") keeps the capital of its first word.
        var prefix = SwiftText.Canonical(word + " ");
        if (keepCapitals.Any(k => SwiftText.Canonical(k).StartsWith(prefix, StringComparison.Ordinal))) return false;
        if (names?.StartsWithName(text) == true) return false;
        return true;
    }
}
