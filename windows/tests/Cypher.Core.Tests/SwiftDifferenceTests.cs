// Not in the Mac suite. Each test pins one place where Swift and C# differ silently, with the
// answer the Mac app gives (checked against the compiled Swift code, see SwiftReferenceTests),
// so the port cannot drift back to the C# default.

using System.Globalization;
using static Cypher.Core.DictationLanguage;

namespace Cypher.Core.Tests;

public class SwiftDifferenceTests
{
    private static readonly DictationLanguage[] En = [English];

    /// <summary>Runs <paramref name="body"/> with the Turkish culture current, where "i".ToUpper() is "İ".</summary>
    private static void InTurkish(Action body)
    {
        var (culture, ui) = (CultureInfo.CurrentCulture, CultureInfo.CurrentUICulture);
        CultureInfo.CurrentCulture = CultureInfo.CurrentUICulture = new CultureInfo("tr-TR");
        try { body(); }
        finally { (CultureInfo.CurrentCulture, CultureInfo.CurrentUICulture) = (culture, ui); }
    }

    // Swift Characters are grapheme clusters; C# chars are UTF-16 code units.

    [Fact]
    public void CombiningAccentStaysWithItsLetter()
    {
        // "é" as "e" plus U+0301: the last code unit is a mark, the last Character is a letter.
        Assert.Equal("We will meet at the cafe\u0301.", SentenceEnd.Close("We will meet at the cafe\u0301"));
        Assert.Equal("E\u0301cole. Ici", TextTidy.Apply("e\u0301cole. ici"));
        var d = new Joiner.Decision(false, true, "");
        Assert.Equal("e\u0301ric came", Joiner.ApplyWithoutTrailingSpace(d, "E\u0301ric came"));
    }

    [Fact]
    public void EmojiAreSingleCharacters()
    {
        // Keycap one: "1", U+FE0F, U+20E3. Swift reads the Character by its first scalar, a digit.
        Assert.Equal("Send me the file 1\uFE0F\u20E3.", SentenceEnd.Close("Send me the file 1\uFE0F\u20E3"));
        // Thumbs up with a skin tone is one Character, and not a letter: no period.
        Assert.Equal("That was great \U0001F44D\U0001F3FD", SentenceEnd.Close("That was great \U0001F44D\U0001F3FD"));
        // A family emoji joined by U+200D is one Character with no letter in it: no word, and
        // the take still gets its period after the last word.
        Assert.Equal(3, SentenceEnd.WordCount("Our family \U0001F468\u200D\U0001F469\u200D\U0001F467 is"));
        Assert.Equal("Our family \U0001F468\u200D\U0001F469\u200D\U0001F467 is here.", SentenceEnd.Close("Our family \U0001F468\u200D\U0001F469\u200D\U0001F467 is here"));
    }

    [Fact]
    public void CarriageReturnLineFeedIsOneNewline()
    {
        Assert.Equal(Joiner.EndingKind.LineBreak, Joiner.EndingOf("first line\r\n").Kind);
        Assert.False(Joiner.NeedsTrailingSpace("List:\r\n", new Joiner.Following.Unknown()));
        // Swift's isNewline also holds the line separator.
        Assert.Equal(Joiner.EndingKind.LineBreak, Joiner.EndingOf("a\u2028").Kind);
    }

    // Case: Swift is locale free and maps whole scalars; .NET defaults to the current culture
    // and maps one char to one char.

    [Fact]
    public void TurkishCultureChangesNothing() => InTurkish(() =>
    {
        Assert.Equal("Istanbul. Izmir too", TextTidy.Apply("istanbul. izmir too"));
        var d = Joiner.Decide(new Joiner.Context.Known("We met in"), "a", 0, null, Joiner.Activity.None, "Istanbul today.");
        Assert.Equal(" istanbul today. ", Joiner.Apply(d, "Istanbul today."));
        Assert.Equal("We will go there IF", SentenceEnd.Close("We will go there IF", English));
        Assert.Equal("She said AI is fine", Replacements.Apply("She said ai is fine", [new DictionaryEntry("AI", "ai")]));
        Assert.Equal("I think so.", Fillers.Remove("UH, I think so.", En));
    });

    [Fact]
    public void FullCaseMappings()
    {
        // Swift upper-cases "ß" to "SS" and the "fi" ligature to "FI" at a sentence start.
        Assert.Equal("SStraße is here", TextTidy.CapitalizeSentences("ßtraße is here"));
        Assert.Equal("FIne words", TextTidy.CapitalizeSentences("ﬁne words"));
        // And lower-cases "İ" to "i" plus a combining dot.
        var d = new Joiner.Decision(false, true, "");
        Assert.Equal("i\u0307stanbul", Joiner.ApplyWithoutTrailingSpace(d, "İstanbul"));
    }

    [Fact]
    public void SwiftLetterIsAlphabetic()
    {
        // A circled letter is So in .NET (char.IsLetter false) but a letter to Swift.
        Assert.False(char.IsLetter('ⓐ'));
        Assert.Equal("Ⓐ circled letter", TextTidy.CapitalizeSentences("ⓐ circled letter"));
    }

    [Fact]
    public void CanonicalEquivalence()
    {
        // Swift's Set<String> finds "Café" (precomposed) for "Cafe" plus U+0301; an ordinal set would not.
        var d = Joiner.Decide(new Joiner.Context.Known("We went to"), "a", 0, null, Joiner.Activity.None, "Cafe\u0301 Central.", keepCapitals: ["Café"]);
        Assert.False(d.LowercaseFirst);
    }

    // Whitespace: Foundation's .whitespaces has no line breaks; string.Trim() would remove them.

    [Fact]
    public void TrimKeepsLineBreaks() => Assert.Equal("Hi\n", Fillers.Remove("Uh, hi\n", En));

    // Regex: ICU and .NET differ in case folding and in what a class sees.

    [Fact]
    public void RegexFoldsCaseLikeIcu()
    {
        // ICU matches final sigma to capital sigma; .NET's IgnoreCase alone does not.
        Assert.Equal("στην Οδός", Replacements.Apply("στην οδός", [new DictionaryEntry("Οδός", "ΟΔΌΣ")]));
        // Deseret (outside the BMP) has case; .NET folds no surrogate pair.
        Assert.Equal("\U00010428x", Replacements.Apply("\U00010400X", [new DictionaryEntry("\U00010428x", "\U00010400X")]));
        // The same folding in a case-insensitive backreference: ICU's "\1" finds "ς" after "σ"
        // (answers from the compiled Swift Stutters).
        Assert.Equal("\u03A3 test", Stutters.Remove("\u03A3 \u03C3 \u03C2 test", En));
        Assert.Equal("\u03A3\u0391\u03A3 plan", Stutters.Remove("\u03A3\u0391\u03A3 \u03C3\u03B1\u03C2 plan", En));
    }

    [Fact]
    public void RegexClassesSeeWholeScalars()
    {
        // A mathematical bold A is a letter: "uh" right after it is part of a word, not a filler.
        Assert.Equal("\U0001D400uh, we go.", Fillers.Remove("\U0001D400uh, we go.", En));
        Assert.Equal("\U0001D400ai", Replacements.Apply("\U0001D400ai", [new DictionaryEntry("AI", "ai")]));
        // An emoji is not: the filler after it goes (and the Mac leaves the comma).
        Assert.Equal("\U0001F600, We go.", Fillers.Remove("\U0001F600uh, we go.", En));
        // U+0345 folds to iota, so ICU's case-insensitive \p{L} holds it.
        Assert.Equal("\u0345Er  umbrella", Fillers.Remove("\u0345Er  umbrella", En));
    }

    [Fact]
    public void DictionaryEscapesLikeNSRegularExpression()
    {
        // The escaped length orders the rules, so the escaped set matters: "/" and "}" are escaped, "]" and "#" are not.
        Assert.Equal("a\\/b\\}c]d#e", Replacements.EscapedPattern("a/b}c]d#e"));
    }

    // Sort stability: Swift's sort keeps equal elements in order; List<T>.Sort does not promise to.

    [Fact]
    public void EqualScoresKeepCandidateOrder()
    {
        // Both totals are exactly 0: the first candidate wins.
        LanguageChoice.Candidate en = new(English, -LanguageChoice.LatinHeadStart, null, 8), ru = new(Russian, 0, null, 8);
        Assert.Equal(English, LanguageChoice.Choose([en, ru], [English, Russian], null, DateTimeOffset.UnixEpoch).Language);
        Assert.Equal(Russian, LanguageChoice.Choose([ru, en], [English, Russian], null, DateTimeOffset.UnixEpoch).Language);
    }

    [Fact]
    public void EqualLengthRulesKeepEntryOrder()
    {
        // "abc" and "ABC" are rules of the same length that both match: the earlier entry wins.
        Assert.Equal("x One y", Replacements.Apply("x abc y", [new DictionaryEntry("One", "abc"), new DictionaryEntry("Two", "ABC")]));
        Assert.Equal("x Two y", Replacements.Apply("x abc y", [new DictionaryEntry("Two", "ABC"), new DictionaryEntry("One", "abc")]));
    }

    // Numbers and time.

    [Fact]
    public void HalvesRoundAwayFromZero()
    {
        // Swift's rounded() makes -30.5 into -31; Math.Round's default would make -30.
        var histogram = new LevelHistogram();
        histogram.Add(-30.5f);
        Assert.Equal(-31, histogram.Percentile(1));
    }

    [Fact]
    public void DurationsAreDoublesLikeTimeInterval()
    {
        var g = new HoldGesture();
        g.KeyDown(0.1);
        // 0.3 - 0.1 in doubles is 0.19999999999999998, as on the Mac; TimeSpan would round it to 0.2.
        Assert.Equal(new HoldGesture.Action.Finish(0.3 - 0.1), g.KeyUp(0.3));
        Assert.NotEqual(0.2, 0.3 - 0.1);
    }

    [Fact]
    public void PreviousWindowIncludesItsEnd()
    {
        var now = DateTimeOffset.FromUnixTimeSeconds(1_000_000);
        LanguageChoice.Candidate[] close = [new(English, -1.0, 0.5, 2), new(Russian, -0.05, 0.5, 2)];
        var d = LanguageChoice.Choose(close, [English, Russian], (Russian, now.AddSeconds(-LanguageChoice.PreviousWindow)), now);
        Assert.Equal(LanguageChoice.Reason.Previous, d.Reason);
    }

    // Persistence: the Mac's JSON encoder writes whole seconds and upper-case UUIDs.

    [Fact]
    public void HistoryDatesKeepWholeSeconds()
    {
        var path = HistoryStoreTests.TempFile();
        var store = new HistoryStore(path);
        store.Add("later", DateTimeOffset.UnixEpoch.AddSeconds(20.7));
        store.Add("before 1970", DateTimeOffset.UnixEpoch.AddSeconds(-0.3));
        store.WaitForWrites();
        var json = File.ReadAllText(path);
        Assert.Contains("\"date\": \"1970-01-01T00:00:20Z\"", json);
        Assert.Contains("\"date\": \"1969-12-31T23:59:59Z\"", json);
        Assert.Contains("\"id\": \"" + store.Items[0].Id.ToString().ToUpperInvariant() + "\"", json);
        // Keys in sorted order, as the Mac writes them.
        Assert.True(json.IndexOf("\"date\"", StringComparison.Ordinal) < json.IndexOf("\"id\"", StringComparison.Ordinal));
        Assert.True(json.IndexOf("\"id\"", StringComparison.Ordinal) < json.IndexOf("\"text\"", StringComparison.Ordinal));
        var reloaded = new HistoryStore(path);
        Assert.Equal(DateTimeOffset.UnixEpoch.AddSeconds(-1), reloaded.Items[0].Date);
        Assert.Equal(DateTimeOffset.UnixEpoch.AddSeconds(20), reloaded.Items[1].Date);
    }

    [Fact]
    public void ReadsTheMacHistoryFormat()
    {
        // A file as the Mac app writes it (spaces before colons, escaped slash).
        var path = HistoryStoreTests.TempFile();
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllText(path, "[\n  {\n    \"date\" : \"1970-01-01T00:00:01Z\",\n    \"id\" : \"E621E1F8-C36C-495A-93FC-0C247A3E6E5F\",\n    \"text\" : \"a\\\"\\/é\"\n  }\n]");
        var item = Assert.Single(new HistoryStore(path).Items);
        Assert.Equal("a\"/é", item.Text);
        Assert.Equal(Guid.Parse("e621e1f8-c36c-495a-93fc-0c247a3e6e5f"), item.Id);
    }

    [Fact]
    public void SearchFoldsLikeFoundation()
    {
        Assert.True(HistoryStore.Contains("Знаешь, мой", "мои"));  // й reads as и
        Assert.True(HistoryStore.Contains("Straße", "STRASSE"));
        Assert.False(HistoryStore.Contains("œuvre", "oe"));       // no collation equivalents
        Assert.False(HistoryStore.Contains("Øl", "ol"));
        Assert.False(HistoryStore.Contains("ŉ", "n"));       // not inside one Character's folding
    }

    // Small things.

    [Fact]
    public void ThreeLetterLocaleCodes()
    {
        Assert.Equal(Ukrainian, DictationLanguages.FromLocale("ukr"));
        Assert.Equal(Russian, DictationLanguages.FromLocale("rus_RU"));
        Assert.Equal(German, DictationLanguages.FromLocale("ger"));
        Assert.Null(DictationLanguages.FromLocale("-ru"));
    }

    [Fact]
    public void LanguageNamesSortOrdinal() =>
        Assert.Equal([English, Bulgarian, Croatian, Czech, Danish], DictationLanguages.PickerOrder.Take(5));
}
