// Replays Fixtures/swift-reference.json: the Mac app's DictationCore, compiled and run over a
// fixed corpus of about 700 strings (hand-picked edge cases plus seeded random mixes of fillers,
// punctuation, odd whitespace, emoji, combining marks, Turkish i and sharp s). Every C# answer
// must equal Swift's. Regenerate with scripts/swift-reference/make-fixture.sh on a Mac.

using System.Text.Json;
using static Cypher.Core.DictationLanguage;

namespace Cypher.Core.Tests;

public class SwiftReferenceTests
{
    private static readonly JsonElement Root = JsonDocument.Parse(File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "Fixtures", "swift-reference.json"))).RootElement;

    private static IEnumerable<JsonElement> Rows(string name) => Root.GetProperty(name).EnumerateArray();

    /// <summary>Collects every mismatch so one run shows them all, and fails with the first few.</summary>
    private sealed class Mismatches
    {
        private readonly List<string> _list = [];
        public int Checked { get; private set; }

        public void Check<T>(string what, string input, T expected, T actual)
        {
            Checked++;
            if (!EqualityComparer<T>.Default.Equals(expected, actual))
                _list.Add($"{what}({Show(input)}): Swift {Show(expected?.ToString())}, C# {Show(actual?.ToString())}");
        }

        public void Assert(int atLeast)
        {
            Xunit.Assert.True(Checked >= atLeast, $"only {Checked} checks ran");
            Xunit.Assert.True(_list.Count == 0, $"{_list.Count} of {Checked} differ:\n" + string.Join("\n", _list.Take(25)));
        }

        private static string Show(string? s) => s is null ? "null" : JsonSerializer.Serialize(s);
    }

    private static readonly Dictionary<string, DictationLanguage[]> FillerSets = new()
    {
        ["en"] = [English], ["ru"] = [Russian], ["de"] = [German], ["fi"] = [Finnish], ["en,de"] = [English, German],
        ["et,fi"] = [Estonian, Finnish], ["en,ru"] = [English, Russian],
    };

    /// <summary>Plays back the Mac tagger's answer for each text of the corpus.</summary>
    private sealed class ReplayedNames : INameTagger
    {
        private readonly Dictionary<string, bool> _answers = Rows("texts")
            .GroupBy(r => r.GetProperty("text").GetString()!, StringComparer.Ordinal)
            .ToDictionary(g => g.Key, g => g.First().GetProperty("name").GetBoolean(), StringComparer.Ordinal);

        public bool StartsWithName(string text) => _answers[text];
    }

    private static readonly ReplayedNames Names = new();

    [Fact]
    public void TextRules()
    {
        var m = new Mismatches();
        var keep = new HashSet<string>(["Acme", "Claude Code", "Café"], SwiftText.CanonicalComparer);
        foreach (var row in Rows("texts"))
        {
            var t = row.GetProperty("text").GetString()!;
            m.Check("TextTidy.Apply", t, row.GetProperty("tidy").GetString(), TextTidy.Apply(t));
            m.Check("CapitalizeSentences", t, row.GetProperty("capitalize").GetString(), TextTidy.CapitalizeSentences(t));
            m.Check("SentenceEnd.Close", t, row.GetProperty("close").GetString(), SentenceEnd.Close(t));
            m.Check("SentenceEnd.Close en", t, row.GetProperty("closeEn").GetString(), SentenceEnd.Close(t, English));
            m.Check("SentenceEnd.Close ru", t, row.GetProperty("closeRu").GetString(), SentenceEnd.Close(t, Russian));
            m.Check("SentenceEnd.Close fr", t, row.GetProperty("closeFr").GetString(), SentenceEnd.Close(t, French));
            m.Check("WordCount", t, row.GetProperty("wordCount").GetInt32(), SentenceEnd.WordCount(t));
            m.Check("Words", t, string.Join("|", row.GetProperty("words").EnumerateArray().Select(w => w.GetString())), string.Join("|", LanguageChoice.Words(t)));
            m.Check("Latin.Allows", t, row.GetProperty("latin").GetBoolean(), Script.Latin.Allows(t));
            m.Check("Cyrillic.Allows", t, row.GetProperty("cyrillic").GetBoolean(), Script.Cyrillic.Allows(t));
            m.Check("Greek.Allows", t, row.GetProperty("greek").GetBoolean(), Script.Greek.Allows(t));
            var ending = Joiner.EndingOf(t);
            var endingName = ending.Kind switch
            {
                Joiner.EndingKind.Whitespace => "whitespace." + char.ToLowerInvariant(ending.After.ToString()[0]) + ending.After.ToString()[1..],
                var k => char.ToLowerInvariant(k.ToString()[0]) + k.ToString()[1..],
            };
            m.Check("Joiner.Ending", t, row.GetProperty("ending").GetString(), endingName);
            m.Check("FirstWordCanBeLowercased", t, row.GetProperty("canLower").GetBoolean(), Joiner.FirstWordCanBeLowercased(t, keep, Names));
            m.Check("NeedsTrailingSpace", t, row.GetProperty("trailing").GetBoolean(), Joiner.NeedsTrailingSpace(t, new Joiner.Following.Unknown()));
            m.Check("LowerFirst", t, row.GetProperty("lowerFirst").GetString(), Joiner.ApplyWithoutTrailingSpace(new Joiner.Decision(false, true, ""), t));
            foreach (var f in row.GetProperty("fillers").EnumerateObject())
                m.Check("Fillers.Remove " + f.Name, t, f.Value.GetString(), Fillers.Remove(t, FillerSets[f.Name]));
        }
        m.Assert(atLeast: 15_000);
    }

    private static void CheckDecision(Mismatches m, string input, JsonElement expected, Joiner.Decision d, string text)
    {
        m.Check("space", input, expected.GetProperty("space").GetBoolean(), d.Space);
        m.Check("lower", input, expected.GetProperty("lower").GetBoolean(), d.LowercaseFirst);
        m.Check("trailing", input, expected.GetProperty("trailing").GetBoolean(), d.TrailingSpace);
        m.Check("reason", input, expected.GetProperty("reason").GetString(), d.Reason);
        m.Check("applied", input, expected.GetProperty("applied").GetString(), Joiner.Apply(d, text));
    }

    [Fact]
    public void JoinerKnownContext()
    {
        var m = new Mismatches();
        foreach (var row in Rows("joins"))
        {
            string before = row.GetProperty("before").GetString()!, text = row.GetProperty("text").GetString()!;
            var d = Joiner.Decide(new Joiner.Context.Known(before), "a", 0, null, Joiner.Activity.None, text, keepCapitals: ["Acme"], names: Names);
            CheckDecision(m, before + " + " + text, row.GetProperty("result"), d, text);
        }
        m.Assert(atLeast: 8_000);
    }

    [Fact]
    public void JoinerFallback()
    {
        var m = new Mismatches();
        foreach (var row in Rows("fallbacks"))
        {
            string last = row.GetProperty("last").GetString()!, text = row.GetProperty("text").GetString()!;
            var activity = Enum.Parse<Joiner.Activity>(row.GetProperty("activity").GetString()!, ignoreCase: true);
            var d = Joiner.Decide(new Joiner.Context.Unknown(), "notes", 100, new Joiner.LastPaste("notes", 90, last), activity, text, names: Names);
            CheckDecision(m, last + " / " + activity + " + " + text, row.GetProperty("result"), d, text);
        }
        m.Assert(atLeast: 1_000);
    }

    [Fact]
    public void DictionaryReplacements()
    {
        var m = new Mismatches();
        foreach (var row in Rows("replacements"))
        {
            var entries = row.GetProperty("entries").EnumerateArray()
                .Select(e => new DictionaryEntry(e.GetProperty("written").GetString()!, e.GetProperty("heard").GetString()!)).ToList();
            var text = row.GetProperty("text").GetString()!;
            m.Check("Replacements.Apply set " + row.GetProperty("set").GetInt32(), text, row.GetProperty("result").GetString(), Replacements.Apply(text, entries));
        }
        m.Assert(atLeast: 180);
    }

    [Fact]
    public void LocaleIdentifiers()
    {
        var m = new Mismatches();
        foreach (var row in Rows("locales"))
        {
            var id = row.GetProperty("id").GetString()!;
            var code = row.GetProperty("code");
            m.Check("FromLocale", id, code.ValueKind == JsonValueKind.Null ? null : code.GetString(), DictationLanguages.FromLocale(id)?.Code());
        }
        m.Assert(atLeast: 20);
    }

    /// <summary>
    /// History search against Foundation's case and diacritic insensitive search. The pairs in
    /// <see cref="KnownSearchDifferences"/> are skipped on purpose and checked in the opposite
    /// direction, so a change on either side shows up.
    /// </summary>
    [Fact]
    public void HistorySearch()
    {
        var m = new Mismatches();
        foreach (var row in Rows("searches"))
        {
            string item = row.GetProperty("item").GetString()!, query = row.GetProperty("query").GetString()!;
            var swift = row.GetProperty("match").GetBoolean();
            if (KnownSearchDifferences.Contains((item, query)))
            {
                Assert.True(swift && !HistoryStore.Contains(item, query), $"{item} ? {query} is no longer a known difference");
                continue;
            }
            m.Check("Search", item + " ? " + query, swift, HistoryStore.Contains(item, query));
        }
        m.Assert(atLeast: 400);
    }

    /// <summary>
    /// Foundation finds the query "ß" at a single "s", but only in text that holds some
    /// non-ASCII character ("s" alone or "abc" give no match; "ß" is "ss" everywhere else). That
    /// looks like a Foundation quirk, not a rule of the app, so the port does not copy it.
    /// </summary>
    internal static readonly HashSet<(string Item, string Query)> KnownSearchDifferences =
    [
        ("İstanbul trip", "ß"),
        ("Ångström", "ß"),
        ("ŉ ǅ ſ ς", "ß"),
    ];
}
